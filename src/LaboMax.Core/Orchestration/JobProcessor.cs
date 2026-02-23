using LaboMax.Core.Workflow;
using LaboMax.Shared;
using LaboMax.Shared.Interfaces;
using LaboMax.Shared.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Diagnostics;
using Telemetry = LaboMax.Shared.Telemetry;

namespace LaboMax.Core.Orchestration;

/// <summary>
/// Interface for processing jobs.
/// </summary>
public interface IJobProcessor
{
    /// <summary>
    /// Processes a single job.
    /// </summary>
    Task<Result<Job>> ProcessJobAsync(Job job, CancellationToken ct = default);
}

/// <summary>
/// Processes jobs through the Plan/Act/Verify/Report cycle.
/// </summary>
/// <remarks>
/// Architecture: Implements the core job processing pipeline.
/// Thread Safety: Thread-safe for concurrent job processing.
/// </remarks>
public sealed class JobProcessor : IJobProcessor
{
    private readonly ILogger<JobProcessor> _logger;
    private readonly IWorkflowEngine _workflowEngine;
    private readonly IDurableQueue _queue;
    private readonly IAuditLog _auditLog;
    private readonly IPolicyEngine _policyEngine;
    private readonly CoreOptions _options;

    public JobProcessor(
        ILogger<JobProcessor> logger,
        IWorkflowEngine workflowEngine,
        IDurableQueue queue,
        IAuditLog auditLog,
        IPolicyEngine policyEngine,
        IOptions<CoreOptions> options)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _workflowEngine = workflowEngine ?? throw new ArgumentNullException(nameof(workflowEngine));
        _queue = queue ?? throw new ArgumentNullException(nameof(queue));
        _auditLog = auditLog ?? throw new ArgumentNullException(nameof(auditLog));
        _policyEngine = policyEngine ?? throw new ArgumentNullException(nameof(policyEngine));
        _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
    }

    /// <inheritdoc />
    public async Task<Result<Job>> ProcessJobAsync(Job job, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(job);

        using var activity = Telemetry.StartJobActivity(job.Id.ToString(), job.Goal.Description);
        var stopwatch = Stopwatch.StartNew();

        _logger.LogInformation(
            "Processing job {JobId}: {Description}",
            job.Id,
            TruncateDescription(job.Goal.Description));

        try
        {
            // ================================================================
            // PHASE 1: PLANNING
            // ================================================================
            job = await UpdateJobStatusAsync(job, JobStatus.Planning, ct).ConfigureAwait(false);

            await LogAuditEventAsync(job, AuditEventType.JobStarted, "Job planning started", ct)
                .ConfigureAwait(false);

            var context = CreateExecutionContext(job);
            var planResult = await _workflowEngine.PlanAsync(job.Goal, context, ct).ConfigureAwait(false);

            if (planResult.IsFailure)
            {
                return await FailJobAsync(job, planResult.Error, stopwatch, ct).ConfigureAwait(false);
            }

            var plan = planResult.Value;
            job = job with { Plan = plan };

            _logger.LogInformation(
                "Plan created for job {JobId} with {StepCount} steps",
                job.Id,
                plan.Steps.Count);

            // ================================================================
            // PHASE 2: EXECUTION
            // ================================================================
            job = await UpdateJobStatusAsync(
                job with { Status = JobStatus.Running, StartedAt = DateTimeOffset.UtcNow },
                JobStatus.Running,
                ct).ConfigureAwait(false);

            var executeResult = await _workflowEngine.ExecuteAsync(plan, job.Id, ct).ConfigureAwait(false);

            if (executeResult.IsFailure)
            {
                // Check if we should retry
                if (job.RetryCount < _options.MaxJobRetries && IsRetryableError(executeResult.Error))
                {
                    return await RetryJobAsync(job, executeResult.Error, ct).ConfigureAwait(false);
                }

                return await FailJobAsync(job, executeResult.Error, stopwatch, ct).ConfigureAwait(false);
            }

            var workflowRun = executeResult.Value;

            // ================================================================
            // PHASE 3: VERIFICATION
            // ================================================================
            if (workflowRun.Status == WorkflowRunStatus.Failed)
            {
                var error = workflowRun.Error ?? Error.Internal("Workflow failed without error details");
                return await FailJobAsync(job, error, stopwatch, ct).ConfigureAwait(false);
            }

            // ================================================================
            // PHASE 4: COMPLETION
            // ================================================================
            job = job with
            {
                Status = JobStatus.Completed,
                CompletedAt = DateTimeOffset.UtcNow,
                Output = workflowRun.FinalOutput
            };

            await _queue.UpdateJobAsync(job.Id.ToString(), job, ct).ConfigureAwait(false);

            stopwatch.Stop();
            Telemetry.JobsCompleted.Add(1);
            Telemetry.JobDuration.Record(stopwatch.ElapsedMilliseconds);

            await LogAuditEventAsync(
                job,
                AuditEventType.JobCompleted,
                $"Job completed successfully in {stopwatch.ElapsedMilliseconds}ms",
                ct,
                new Dictionary<string, object>
                {
                    ["durationMs"] = stopwatch.ElapsedMilliseconds,
                    ["stepsExecuted"] = workflowRun.StepResults.Count
                }).ConfigureAwait(false);

            _logger.LogInformation(
                "Job {JobId} completed successfully in {Duration}ms",
                job.Id,
                stopwatch.ElapsedMilliseconds);

            return job;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            _logger.LogWarning("Job {JobId} was cancelled", job.Id);

            job = job with
            {
                Status = JobStatus.Cancelled,
                CompletedAt = DateTimeOffset.UtcNow
            };

            await _queue.UpdateJobAsync(job.Id.ToString(), job, ct).ConfigureAwait(false);
            await LogAuditEventAsync(job, AuditEventType.JobCancelled, "Job cancelled", ct)
                .ConfigureAwait(false);

            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error processing job {JobId}", job.Id);
            Telemetry.RecordException(activity, ex);

            var error = Error.Internal($"Unexpected error: {ex.Message}");
            return await FailJobAsync(job, error, stopwatch, ct).ConfigureAwait(false);
        }
    }

    private async Task<Job> UpdateJobStatusAsync(Job job, JobStatus status, CancellationToken ct)
    {
        var updatedJob = job with { Status = status };
        await _queue.UpdateJobAsync(job.Id.ToString(), updatedJob, ct).ConfigureAwait(false);
        return updatedJob;
    }

    private async Task<Result<Job>> FailJobAsync(
        Job job,
        Error error,
        Stopwatch stopwatch,
        CancellationToken ct)
    {
        stopwatch.Stop();

        job = job with
        {
            Status = JobStatus.Failed,
            CompletedAt = DateTimeOffset.UtcNow,
            Error = error
        };

        await _queue.UpdateJobAsync(job.Id.ToString(), job, ct).ConfigureAwait(false);

        Telemetry.JobsFailed.Add(1);
        Telemetry.JobDuration.Record(stopwatch.ElapsedMilliseconds);

        await LogAuditEventAsync(
            job,
            AuditEventType.JobFailed,
            $"Job failed: {error.Message}",
            ct,
            new Dictionary<string, object>
            {
                ["errorCode"] = error.Code,
                ["durationMs"] = stopwatch.ElapsedMilliseconds
            }).ConfigureAwait(false);

        _logger.LogError(
            "Job {JobId} failed: [{ErrorCode}] {ErrorMessage}",
            job.Id,
            error.Code,
            error.Message);

        return error;
    }

    private async Task<Result<Job>> RetryJobAsync(Job job, Error error, CancellationToken ct)
    {
        var retryCount = job.RetryCount + 1;

        _logger.LogWarning(
            "Retrying job {JobId} (attempt {Attempt}/{MaxAttempts}): {Error}",
            job.Id,
            retryCount,
            _options.MaxJobRetries,
            error.Message);

        job = job with
        {
            Status = JobStatus.Pending,
            RetryCount = retryCount,
            Error = null
        };

        await _queue.UpdateJobAsync(job.Id.ToString(), job, ct).ConfigureAwait(false);

        await LogAuditEventAsync(
            job,
            AuditEventType.JobRetried,
            $"Job queued for retry (attempt {retryCount})",
            ct,
            new Dictionary<string, object>
            {
                ["retryCount"] = retryCount,
                ["previousError"] = error.Code
            }).ConfigureAwait(false);

        // Re-enqueue for processing
        return job;
    }

    private static bool IsRetryableError(Error error)
    {
        return error.Category is
            ErrorCategory.Timeout or
            ErrorCategory.RateLimit or
            ErrorCategory.External or
            ErrorCategory.CircuitBreaker;
    }

    private IExecutionContext CreateExecutionContext(Job job)
    {
        return new ExecutionContext(job.Id, job.TraceId ?? Guid.NewGuid().ToString());
    }

    private async Task LogAuditEventAsync(
        Job job,
        AuditEventType eventType,
        string description,
        CancellationToken ct,
        IReadOnlyDictionary<string, object>? metadata = null)
    {
        await _auditLog.LogAsync(new AuditEvent
        {
            Id = Guid.NewGuid(),
            EventType = eventType,
            Severity = eventType switch
            {
                AuditEventType.JobFailed => AuditSeverity.Error,
                AuditEventType.JobCancelled => AuditSeverity.Warning,
                AuditEventType.JobRetried => AuditSeverity.Warning,
                _ => AuditSeverity.Info
            },
            Source = nameof(JobProcessor),
            Description = description,
            JobId = job.Id,
            TraceId = job.TraceId,
            Metadata = metadata
        }, ct).ConfigureAwait(false);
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

/// <summary>
/// Execution context implementation.
/// </summary>
internal sealed class ExecutionContext : IExecutionContext
{
    private readonly Dictionary<string, object> _values = new();

    public JobId JobId { get; }
    public string TraceId { get; }

    public ExecutionContext(JobId jobId, string traceId)
    {
        JobId = jobId;
        TraceId = traceId;
    }

    public T? Get<T>(string key)
    {
        if (_values.TryGetValue(key, out var value) && value is T typedValue)
        {
            return typedValue;
        }
        return default;
    }

    public void Set<T>(string key, T value)
    {
        ArgumentNullException.ThrowIfNull(key);

        if (value is null)
        {
            _values.Remove(key);
        }
        else
        {
            _values[key] = value;
        }
    }

    public IReadOnlyDictionary<string, object> GetAll()
    {
        return _values;
    }
}
