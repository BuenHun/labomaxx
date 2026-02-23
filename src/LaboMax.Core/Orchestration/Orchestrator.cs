using LaboMax.Core.Workflow;
using LaboMax.Shared;
using LaboMax.Shared.Interfaces;
using LaboMax.Shared.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Collections.Concurrent;
using Telemetry = LaboMax.Shared.Telemetry;

namespace LaboMax.Core.Orchestration;

/// <summary>
/// Orchestrator interface for job management.
/// </summary>
public interface IOrchestrator
{
    /// <summary>
    /// Submits a new goal for processing.
    /// </summary>
    Task<Result<Job>> SubmitGoalAsync(Goal goal, CancellationToken ct = default);

    /// <summary>
    /// Gets the status of a job.
    /// </summary>
    Task<Result<Job>> GetJobAsync(JobId id, CancellationToken ct = default);

    /// <summary>
    /// Cancels a job.
    /// </summary>
    Task<Result<Unit>> CancelJobAsync(JobId id, CancellationToken ct = default);

    /// <summary>
    /// Lists jobs by status.
    /// </summary>
    Task<IReadOnlyList<Job>> ListJobsAsync(
        IEnumerable<JobStatus>? statuses = null,
        int limit = 100,
        CancellationToken ct = default);
}

/// <summary>
/// Main orchestrator implementing Plan/Act/Verify/Report cycle.
/// </summary>
/// <remarks>
/// Architecture: Orchestrates the entire job lifecycle from goal to completion.
/// Thread Safety: Thread-safe for concurrent job submission.
/// </remarks>
public sealed class Orchestrator : IOrchestrator
{
    private readonly ILogger<Orchestrator> _logger;
    private readonly IDurableQueue _queue;
    private readonly IWorkflowEngine _workflowEngine;
    private readonly IAuditLog _auditLog;
    private readonly IPolicyEngine _policyEngine;
    private readonly CoreOptions _options;
    private readonly ConcurrentDictionary<JobId, CancellationTokenSource> _runningJobs = new();

    public Orchestrator(
        ILogger<Orchestrator> logger,
        IDurableQueue queue,
        IWorkflowEngine workflowEngine,
        IAuditLog auditLog,
        IPolicyEngine policyEngine,
        IOptions<CoreOptions> options)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _queue = queue ?? throw new ArgumentNullException(nameof(queue));
        _workflowEngine = workflowEngine ?? throw new ArgumentNullException(nameof(workflowEngine));
        _auditLog = auditLog ?? throw new ArgumentNullException(nameof(auditLog));
        _policyEngine = policyEngine ?? throw new ArgumentNullException(nameof(policyEngine));
        _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
    }

    /// <inheritdoc />
    public async Task<Result<Job>> SubmitGoalAsync(Goal goal, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(goal);

        using var activity = Telemetry.StartActivity("Orchestrator.SubmitGoal");
        var traceId = activity?.TraceId.ToString() ?? Guid.NewGuid().ToString();

        var job = new Job
        {
            Id = JobId.New(),
            Goal = goal,
            Status = JobStatus.Pending,
            CreatedAt = DateTimeOffset.UtcNow,
            TraceId = traceId
        };

        activity?.SetTag("job.id", job.Id.ToString());

        _logger.LogInformation(
            "Submitting goal: {Description} as Job {JobId}",
            TruncateDescription(goal.Description),
            job.Id);

        // Enqueue the job
        var enqueueResult = await _queue.EnqueueAsync("jobs", job, ct: ct).ConfigureAwait(false);
        if (enqueueResult.IsFailure)
        {
            _logger.LogError("Failed to enqueue job {JobId}: {Error}", job.Id, enqueueResult.Error);
            return enqueueResult.Error;
        }

        // Log audit event
        await _auditLog.LogAsync(new AuditEvent
        {
            Id = Guid.NewGuid(),
            EventType = AuditEventType.JobCreated,
            Severity = AuditSeverity.Info,
            Source = nameof(Orchestrator),
            Description = $"Job created: {TruncateDescription(goal.Description)}",
            JobId = job.Id,
            TraceId = traceId,
            Metadata = new Dictionary<string, object>
            {
                ["priority"] = goal.Priority.ToString(),
                ["hasDeadline"] = goal.Deadline.HasValue
            }
        }, ct).ConfigureAwait(false);

        Telemetry.JobsCreated.Add(1);

        return job;
    }

    /// <inheritdoc />
    public async Task<Result<Job>> GetJobAsync(JobId id, CancellationToken ct = default)
    {
        var result = await _queue.GetJobAsync(id.ToString(), ct).ConfigureAwait(false);
        if (result.IsFailure)
        {
            return result.Error;
        }
        return result.Value ?? Result<Job>.Failure(Error.NotFound($"Job {id} not found"));
    }

    /// <inheritdoc />
    public async Task<Result<Unit>> CancelJobAsync(JobId id, CancellationToken ct = default)
    {
        using var activity = Telemetry.StartActivity("Orchestrator.CancelJob");
        activity?.SetTag("job.id", id.ToString());

        _logger.LogInformation("Cancelling job {JobId}", id);

        // Get the job first
        var jobResult = await _queue.GetJobAsync(id.ToString(), ct).ConfigureAwait(false);
        if (jobResult.IsFailure)
        {
            return jobResult.Error;
        }

        var job = jobResult.Value;
        if (job is null)
        {
            return Error.NotFound($"Job {id} not found");
        }

        // Check if job can be cancelled
        if (job.Status is JobStatus.Completed or JobStatus.Cancelled or JobStatus.Failed)
        {
            return Error.Conflict($"Job {id} is already in terminal state: {job.Status}");
        }

        // Cancel the running job if it exists
        if (_runningJobs.TryGetValue(id, out var cts))
        {
            await cts.CancelAsync().ConfigureAwait(false);
        }

        // Update job status
        var updatedJob = job with
        {
            Status = JobStatus.Cancelled,
            CompletedAt = DateTimeOffset.UtcNow
        };

        var updateResult = await _queue.UpdateJobAsync(id.ToString(), updatedJob, ct).ConfigureAwait(false);
        if (updateResult.IsFailure)
        {
            return updateResult.Error;
        }

        // Log audit event
        await _auditLog.LogAsync(new AuditEvent
        {
            Id = Guid.NewGuid(),
            EventType = AuditEventType.JobCancelled,
            Severity = AuditSeverity.Warning,
            Source = nameof(Orchestrator),
            Description = $"Job cancelled: {id}",
            JobId = id,
            TraceId = job.TraceId
        }, ct).ConfigureAwait(false);

        return Unit.Value;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Job>> ListJobsAsync(
        IEnumerable<JobStatus>? statuses = null,
        int limit = 100,
        CancellationToken ct = default)
    {
        var statusList = statuses?.ToList() ?? [];

        if (statusList.Count == 0)
        {
            // Return all recent jobs
            var pendingResult = await _queue.GetJobsByStatusAsync(JobStatus.Pending, limit / 3, ct);
            var runningResult = await _queue.GetJobsByStatusAsync(JobStatus.Running, limit / 3, ct);
            var completedResult = await _queue.GetJobsByStatusAsync(JobStatus.Completed, limit / 3, ct);

            var pending = pendingResult.IsSuccess ? pendingResult.Value : [];
            var running = runningResult.IsSuccess ? runningResult.Value : [];
            var completed = completedResult.IsSuccess ? completedResult.Value : [];

            return [.. pending, .. running, .. completed];
        }

        var jobs = new List<Job>();
        foreach (var status in statusList)
        {
            var statusJobsResult = await _queue.GetJobsByStatusAsync(status, limit, ct);
            if (statusJobsResult.IsSuccess)
            {
                jobs.AddRange(statusJobsResult.Value);
            }
        }

        return jobs.Take(limit).ToList();
    }

    /// <summary>
    /// Registers a running job for cancellation support.
    /// </summary>
    internal void RegisterRunningJob(JobId id, CancellationTokenSource cts)
    {
        _runningJobs[id] = cts;
    }

    /// <summary>
    /// Unregisters a completed job.
    /// </summary>
    internal void UnregisterRunningJob(JobId id)
    {
        _runningJobs.TryRemove(id, out _);
    }

    private static string TruncateDescription(string description, int maxLength = 100)
    {
        if (description.Length <= maxLength)
        {
            return description;
        }
        return description[..(maxLength - 3)] + "...";
    }
}
