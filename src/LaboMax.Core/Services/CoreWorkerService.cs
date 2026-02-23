using LaboMax.Core.Orchestration;
using LaboMax.Shared;
using LaboMax.Shared.Interfaces;
using LaboMax.Shared.Models;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Threading.Channels;
using Telemetry = LaboMax.Shared.Telemetry;

namespace LaboMax.Core.Services;

/// <summary>
/// Background service that processes jobs from the durable queue.
/// </summary>
/// <remarks>
/// Architecture: Worker pattern with bounded parallelism.
/// Thread Safety: Thread-safe with channel-based work distribution.
/// </remarks>
public sealed class CoreWorkerService : BackgroundService
{
    private readonly ILogger<CoreWorkerService> _logger;
    private readonly IDurableQueue _queue;
    private readonly IJobProcessor _jobProcessor;
    private readonly Orchestrator _orchestrator;
    private readonly CoreOptions _options;
    private readonly Channel<Job> _jobChannel;

    public CoreWorkerService(
        ILogger<CoreWorkerService> logger,
        IDurableQueue queue,
        IJobProcessor jobProcessor,
        IOrchestrator orchestrator,
        IOptions<CoreOptions> options)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _queue = queue ?? throw new ArgumentNullException(nameof(queue));
        _jobProcessor = jobProcessor ?? throw new ArgumentNullException(nameof(jobProcessor));
        _orchestrator = (Orchestrator)(orchestrator ?? throw new ArgumentNullException(nameof(orchestrator)));
        _options = options?.Value ?? throw new ArgumentNullException(nameof(options));

        _jobChannel = Channel.CreateBounded<Job>(new BoundedChannelOptions(_options.MaxConcurrentJobs * 2)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = false,
            SingleWriter = true
        });
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation(
            "CoreWorkerService starting with {MaxConcurrent} concurrent workers",
            _options.MaxConcurrentJobs);

        // Start worker tasks
        var workers = Enumerable.Range(0, _options.MaxConcurrentJobs)
            .Select(i => ProcessJobsAsync(i, stoppingToken))
            .ToList();

        // Start the producer task
        var producer = ProduceJobsAsync(stoppingToken);

        try
        {
            await Task.WhenAll([producer, .. workers]).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            _logger.LogInformation("CoreWorkerService stopping gracefully");
        }
    }

    private async Task ProduceJobsAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var jobResult = await _queue.DequeueAsync<Job>("jobs", TimeSpan.FromMinutes(5), ct).ConfigureAwait(false);

                if (jobResult.IsSuccess && jobResult.Value is not null)
                {
                    await _jobChannel.Writer.WriteAsync(jobResult.Value.Payload, ct).ConfigureAwait(false);
                    _logger.LogDebug("Job {JobId} queued for processing", jobResult.Value.Payload.Id);
                }
                else
                {
                    // No jobs available, wait before polling again
                    await Task.Delay(_options.JobPollingIntervalMs, ct).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error dequeuing job");
                await Task.Delay(_options.JobPollingIntervalMs, ct).ConfigureAwait(false);
            }
        }

        _jobChannel.Writer.Complete();
    }

    private async Task ProcessJobsAsync(int workerId, CancellationToken ct)
    {
        _logger.LogDebug("Worker {WorkerId} started", workerId);

        await foreach (var job in _jobChannel.Reader.ReadAllAsync(ct).ConfigureAwait(false))
        {
            using var jobCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            jobCts.CancelAfter(TimeSpan.FromSeconds(_options.DefaultJobTimeoutSeconds));

            _orchestrator.RegisterRunningJob(job.Id, jobCts);

            try
            {
                _logger.LogDebug("Worker {WorkerId} processing job {JobId}", workerId, job.Id);

                // OpenTelemetry 분산 추적 시작
                using var activity = Telemetry.StartJobActivity(job.Id.ToString(), job.Goal.Description);
                activity?.SetTag("worker.id", workerId);

                var result = await _jobProcessor.ProcessJobAsync(job, jobCts.Token).ConfigureAwait(false);

                if (result.IsSuccess)
                {
                    activity?.SetStatus(System.Diagnostics.ActivityStatusCode.Ok);
                    Telemetry.JobsCompleted.Add(1);
                    _logger.LogDebug(
                        "Worker {WorkerId} completed job {JobId}",
                        workerId,
                        job.Id);
                }
                else
                {
                    Telemetry.RecordError(activity, result.Error);
                    Telemetry.JobsFailed.Add(1);
                    _logger.LogWarning(
                        "Worker {WorkerId} failed job {JobId}: {Error}",
                        workerId,
                        job.Id,
                        result.Error.Message);
                }
            }
            catch (OperationCanceledException) when (jobCts.IsCancellationRequested && !ct.IsCancellationRequested)
            {
                _logger.LogWarning("Job {JobId} timed out", job.Id);

                await UpdateJobAsTimedOutAsync(job, ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Worker {WorkerId} encountered error processing job {JobId}", workerId, job.Id);
            }
            finally
            {
                _orchestrator.UnregisterRunningJob(job.Id);
            }

            // Update pending jobs metric
            var pendingCountResult = await _queue.GetPendingCountAsync("jobs", ct).ConfigureAwait(false);
            if (pendingCountResult.IsSuccess)
            {
                Telemetry.SetPendingJobs(pendingCountResult.Value);
            }
        }

        _logger.LogDebug("Worker {WorkerId} stopped", workerId);
    }

    private async Task UpdateJobAsTimedOutAsync(Job job, CancellationToken ct)
    {
        var timedOutJob = job with
        {
            Status = JobStatus.Failed,
            CompletedAt = DateTimeOffset.UtcNow,
            Error = Error.Timeout(
                "Job execution timed out",
                _options.DefaultJobTimeoutSeconds * 1000)
        };

        await _queue.UpdateJobAsync(job.Id.ToString(), timedOutJob, ct).ConfigureAwait(false);
        Telemetry.JobsFailed.Add(1);
    }
}
