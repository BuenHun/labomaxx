using LaboMax.Core.Api;
using LaboMax.Core.Orchestration;
using LaboMax.Shared;
using LaboMax.Shared.Interfaces;
using LaboMax.Shared.Models;
using Microsoft.Extensions.Logging;

namespace LaboMax.Core.Services;

/// <summary>
/// Implementation of IJobService that manages job lifecycle.
/// </summary>
public sealed class JobService : IJobService
{
    private readonly ILogger<JobService> _logger;
    private readonly IDurableQueue _queue;
    private readonly IJobProcessor _jobProcessor;
    private readonly IAuditLog _auditLog;

    public JobService(
        ILogger<JobService> logger,
        IDurableQueue queue,
        IJobProcessor jobProcessor,
        IAuditLog auditLog)
    {
        _logger = logger;
        _queue = queue;
        _jobProcessor = jobProcessor;
        _auditLog = auditLog;
    }

    public async Task<Result<JobListResponse>> ListJobsAsync(JobQuery query, CancellationToken ct = default)
    {
        try
        {
            IReadOnlyList<Job> jobs;

            if (query.Status.HasValue)
            {
                var result = await _queue.GetJobsByStatusAsync(query.Status.Value, query.Limit, ct);
                if (result.IsFailure)
                {
                    return result.Error;
                }
                jobs = result.Value;
            }
            else
            {
                // Get all jobs by fetching each status
                var allJobs = new List<Job>();
                foreach (var status in Enum.GetValues<JobStatus>())
                {
                    var result = await _queue.GetJobsByStatusAsync(status, query.Limit, ct);
                    if (result.IsSuccess)
                    {
                        allJobs.AddRange(result.Value);
                    }
                }
                jobs = allJobs.OrderByDescending(j => j.CreatedAt).Take(query.Limit).ToList();
            }

            return new JobListResponse
            {
                Items = jobs,
                TotalCount = jobs.Count,
                NextCursor = jobs.Count >= query.Limit ? jobs.LastOrDefault()?.Id.ToString() : null
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to list jobs");
            return Error.Internal($"Failed to list jobs: {ex.Message}");
        }
    }

    public async Task<Result<Job>> GetJobAsync(JobId id, CancellationToken ct = default)
    {
        try
        {
            var result = await _queue.GetJobAsync(id.ToString(), ct);
            if (result.IsFailure)
            {
                return result.Error;
            }
            if (result.Value is null)
            {
                return Error.NotFound("Job", id.ToString());
            }
            return result.Value;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get job {JobId}", id);
            return Error.Internal($"Failed to get job: {ex.Message}");
        }
    }

    public async Task<Result<Job>> CreateJobAsync(Goal goal, JobOptions? options, CancellationToken ct = default)
    {
        try
        {
            var job = new Job
            {
                Id = new JobId(Guid.NewGuid()),
                Goal = goal,
                Status = JobStatus.Pending,
                CreatedAt = DateTimeOffset.UtcNow,
                TraceId = Guid.NewGuid().ToString()
            };

            await _queue.EnqueueAsync("jobs", job, 0, null, ct);

            _logger.LogInformation("Created job {JobId}: {Description}", job.Id, goal.Description);

            await _auditLog.LogAsync(new AuditEvent
            {
                Id = Guid.NewGuid(),
                EventType = AuditEventType.JobCreated,
                Severity = AuditSeverity.Info,
                Source = nameof(JobService),
                Description = $"Job created: {goal.Description}",
                JobId = job.Id,
                TraceId = job.TraceId
            }, ct);

            // Start processing async (fire and forget for now)
            _ = Task.Run(async () =>
            {
                try
                {
                    await _jobProcessor.ProcessJobAsync(job, CancellationToken.None);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Background job processing failed for {JobId}", job.Id);
                }
            }, CancellationToken.None);

            return job;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to create job");
            return Error.Internal($"Failed to create job: {ex.Message}");
        }
    }

    public async Task<Result<Unit>> CancelJobAsync(JobId id, CancellationToken ct = default)
    {
        try
        {
            var result = await _queue.GetJobAsync(id.ToString(), ct);
            if (result.IsFailure) return result.Error;
            var job = result.Value;
            if (job is null)
            {
                return Error.NotFound("Job", id.ToString());
            }

            if (job.Status is JobStatus.Completed or JobStatus.Failed or JobStatus.Cancelled)
            {
                return Error.Conflict($"Cannot cancel job in {job.Status} state");
            }

            var cancelledJob = job with
            {
                Status = JobStatus.Cancelled,
                CompletedAt = DateTimeOffset.UtcNow
            };

            await _queue.UpdateJobAsync(id.ToString(), cancelledJob, ct);

            await _auditLog.LogAsync(new AuditEvent
            {
                Id = Guid.NewGuid(),
                EventType = AuditEventType.JobCancelled,
                Severity = AuditSeverity.Warning,
                Source = nameof(JobService),
                Description = "Job cancelled by user",
                JobId = id,
                TraceId = job.TraceId
            }, ct);

            return Unit.Value;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to cancel job {JobId}", id);
            return Error.Internal($"Failed to cancel job: {ex.Message}");
        }
    }

    public async Task<Result<IReadOnlyList<StepResult>>> GetJobStepsAsync(JobId id, CancellationToken ct = default)
    {
        try
        {
            var result = await _queue.GetJobAsync(id.ToString(), ct);
            if (result.IsFailure) return result.Error;
            var job = result.Value;
            if (job is null)
            {
                return Error.NotFound("Job", id.ToString());
            }

            // Get steps from the workflow run if available
            var steps = job.Plan?.Steps.Select((s, i) => new StepResult
            {
                StepId = s.Id,
                Status = StepStatus.Pending,
                StartedAt = job.StartedAt ?? DateTimeOffset.UtcNow,
                Output = null
            }).ToList() ?? new List<StepResult>();

            return Result<IReadOnlyList<StepResult>>.Success(steps);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get job steps {JobId}", id);
            return Error.Internal($"Failed to get job steps: {ex.Message}");
        }
    }

    public async Task<Result<Job>> RetryJobAsync(JobId id, CancellationToken ct = default)
    {
        try
        {
            var result = await _queue.GetJobAsync(id.ToString(), ct);
            if (result.IsFailure) return result.Error;
            var job = result.Value;
            if (job is null)
            {
                return Error.NotFound("Job", id.ToString());
            }

            if (job.Status != JobStatus.Failed)
            {
                return Error.Conflict($"Can only retry failed jobs, current status: {job.Status}");
            }

            var retriedJob = job with
            {
                Status = JobStatus.Pending,
                RetryCount = job.RetryCount + 1,
                Error = null,
                CompletedAt = null
            };

            await _queue.UpdateJobAsync(id.ToString(), retriedJob, ct);

            // Start processing
            _ = Task.Run(async () =>
            {
                await _jobProcessor.ProcessJobAsync(retriedJob, CancellationToken.None);
            }, CancellationToken.None);

            return retriedJob;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to retry job {JobId}", id);
            return Error.Internal($"Failed to retry job: {ex.Message}");
        }
    }

    public async Task<Result<Job>> PauseJobAsync(JobId id, CancellationToken ct = default)
    {
        try
        {
            var result = await _queue.GetJobAsync(id.ToString(), ct);
            if (result.IsFailure) return result.Error;
            var job = result.Value;
            if (job is null)
            {
                return Error.NotFound("Job", id.ToString());
            }

            if (job.Status != JobStatus.Running)
            {
                return Error.Conflict($"Can only pause running jobs, current status: {job.Status}");
            }

            var pausedJob = job with { Status = JobStatus.Paused };
            await _queue.UpdateJobAsync(id.ToString(), pausedJob, ct);

            return pausedJob;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to pause job {JobId}", id);
            return Error.Internal($"Failed to pause job: {ex.Message}");
        }
    }

    public async Task<Result<Job>> ResumeJobAsync(JobId id, CancellationToken ct = default)
    {
        try
        {
            var result = await _queue.GetJobAsync(id.ToString(), ct);
            if (result.IsFailure) return result.Error;
            var job = result.Value;
            if (job is null)
            {
                return Error.NotFound("Job", id.ToString());
            }

            if (job.Status != JobStatus.Paused)
            {
                return Error.Conflict($"Can only resume paused jobs, current status: {job.Status}");
            }

            var resumedJob = job with { Status = JobStatus.Running };
            await _queue.UpdateJobAsync(id.ToString(), resumedJob, ct);

            // Continue processing
            _ = Task.Run(async () =>
            {
                await _jobProcessor.ProcessJobAsync(resumedJob, CancellationToken.None);
            }, CancellationToken.None);

            return resumedJob;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to resume job {JobId}", id);
            return Error.Internal($"Failed to resume job: {ex.Message}");
        }
    }
}
