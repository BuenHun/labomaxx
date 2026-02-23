using LaboMax.Shared.Models;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Threading.Channels;

namespace LaboMax.Worker.Services;

/// <summary>
/// Main worker service that processes tasks from Core.
/// </summary>
/// <remarks>
/// Architecture: Headless worker that fetches and executes tasks.
/// Thread Safety: Thread-safe with concurrent task processing.
/// </remarks>
public sealed class WorkerService : BackgroundService
{
    private readonly ILogger<WorkerService> _logger;
    private readonly WorkerOptions _options;
    private readonly CoreClient _coreClient;
    private readonly PluginHostManager _pluginManager;
    private readonly Channel<WorkItem> _workQueue;
    private readonly SemaphoreSlim _concurrencyLimit;

    public WorkerService(
        ILogger<WorkerService> logger,
        IOptions<WorkerOptions> options,
        CoreClient coreClient,
        PluginHostManager pluginManager)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
        _coreClient = coreClient ?? throw new ArgumentNullException(nameof(coreClient));
        _pluginManager = pluginManager ?? throw new ArgumentNullException(nameof(pluginManager));

        _workQueue = Channel.CreateBounded<WorkItem>(new BoundedChannelOptions(_options.MaxConcurrentTasks * 2)
        {
            FullMode = BoundedChannelFullMode.Wait
        });

        _concurrencyLimit = new SemaphoreSlim(_options.MaxConcurrentTasks);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Worker {WorkerId} starting", _options.WorkerId);

        // Register with Core
        await RegisterWithCoreAsync(stoppingToken).ConfigureAwait(false);

        // Start work processors
        var processors = Enumerable.Range(0, _options.MaxConcurrentTasks)
            .Select(_ => ProcessWorkAsync(stoppingToken))
            .ToList();

        // Start heartbeat
        var heartbeat = SendHeartbeatsAsync(stoppingToken);

        // Start polling for work
        var polling = PollForWorkAsync(stoppingToken);

        try
        {
            await Task.WhenAll([.. processors, heartbeat, polling]).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            _logger.LogInformation("Worker shutting down");
        }

        // Deregister
        await DeregisterFromCoreAsync(CancellationToken.None).ConfigureAwait(false);

        _logger.LogInformation("Worker {WorkerId} stopped", _options.WorkerId);
    }

    private async Task RegisterWithCoreAsync(CancellationToken ct)
    {
        var retryCount = 0;
        const int maxRetries = 10;

        while (!ct.IsCancellationRequested && retryCount < maxRetries)
        {
            try
            {
                await _coreClient.RegisterWorkerAsync(
                    _options.WorkerId,
                    _options.MaxConcurrentTasks,
                    ct).ConfigureAwait(false);

                _logger.LogInformation("Registered with Core successfully");
                return;
            }
            catch (Exception ex)
            {
                retryCount++;
                _logger.LogWarning(ex,
                    "Failed to register with Core, attempt {Attempt}/{MaxAttempts}",
                    retryCount, maxRetries);

                var delay = TimeSpan.FromSeconds(Math.Min(30, Math.Pow(2, retryCount)));
                await Task.Delay(delay, ct).ConfigureAwait(false);
            }
        }

        throw new InvalidOperationException("Failed to register with Core after multiple attempts");
    }

    private async Task DeregisterFromCoreAsync(CancellationToken ct)
    {
        try
        {
            await _coreClient.DeregisterWorkerAsync(_options.WorkerId, ct).ConfigureAwait(false);
            _logger.LogInformation("Deregistered from Core");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to deregister from Core");
        }
    }

    private async Task SendHeartbeatsAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(_options.HeartbeatInterval, ct).ConfigureAwait(false);

                var health = new WorkerHealth
                {
                    WorkerId = _options.WorkerId,
                    ActiveTasks = _options.MaxConcurrentTasks - _concurrencyLimit.CurrentCount,
                    AvailableCapacity = _concurrencyLimit.CurrentCount,
                    MemoryUsageMb = GC.GetTotalMemory(false) / (1024 * 1024),
                    IsHealthy = true
                };

                await _coreClient.SendHeartbeatAsync(health, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to send heartbeat");
            }
        }
    }

    private async Task PollForWorkAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                // Only poll if we have capacity
                if (_concurrencyLimit.CurrentCount == 0)
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), ct).ConfigureAwait(false);
                    continue;
                }

                var work = await _coreClient.RequestWorkAsync(
                    _options.WorkerId,
                    _concurrencyLimit.CurrentCount,
                    ct).ConfigureAwait(false);

                if (work is not null)
                {
                    _logger.LogDebug("Received work item: {WorkId}", work.Id);
                    await _workQueue.Writer.WriteAsync(work, ct).ConfigureAwait(false);
                }
                else
                {
                    // No work available, wait before polling again
                    await Task.Delay(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error polling for work");
                await Task.Delay(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
            }
        }
    }

    private async Task ProcessWorkAsync(CancellationToken ct)
    {
        await foreach (var work in _workQueue.Reader.ReadAllAsync(ct))
        {
            await _concurrencyLimit.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(_options.TaskTimeout);

                await ExecuteWorkItemAsync(work, cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error processing work item {WorkId}", work.Id);
                await ReportFailureAsync(work, ex.Message, ct).ConfigureAwait(false);
            }
            finally
            {
                _concurrencyLimit.Release();
            }
        }
    }

    private async Task ExecuteWorkItemAsync(WorkItem work, CancellationToken ct)
    {
        _logger.LogInformation(
            "Executing work item {WorkId}: {PluginId}.{Action}",
            work.Id,
            work.PluginId,
            work.ActionName);

        try
        {
            // Ensure plugin is loaded
            var pluginResult = await _pluginManager.EnsurePluginLoadedAsync(
                work.PluginId,
                work.PluginPath,
                ct).ConfigureAwait(false);

            if (pluginResult.IsFailure)
            {
                await ReportFailureAsync(work, pluginResult.Error.Message, ct).ConfigureAwait(false);
                return;
            }

            // Execute the action
            var result = await _pluginManager.ExecuteAsync(
                work.PluginId,
                work.Input,
                ct).ConfigureAwait(false);

            if (result.IsSuccess)
            {
                _logger.LogInformation("Work item {WorkId} completed successfully", work.Id);
                await _coreClient.ReportSuccessAsync(
                    work.Id,
                    result.Value,
                    ct).ConfigureAwait(false);
            }
            else
            {
                _logger.LogWarning(
                    "Work item {WorkId} failed: {Error}",
                    work.Id,
                    result.Error.Message);
                await ReportFailureAsync(work, result.Error.Message, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            await ReportFailureAsync(work, "Task timed out", ct).ConfigureAwait(false);
        }
    }

    private async Task ReportFailureAsync(WorkItem work, string error, CancellationToken ct)
    {
        try
        {
            await _coreClient.ReportFailureAsync(work.Id, error, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to report failure for work item {WorkId}", work.Id);
        }
    }
}

/// <summary>
/// Work item from Core.
/// </summary>
public sealed class WorkItem
{
    public required string Id { get; init; }
    public required string PluginId { get; init; }
    public required string PluginPath { get; init; }
    public required string ActionName { get; init; }
    public required ActionInput Input { get; init; }
    public required TimeSpan Timeout { get; init; }
}

/// <summary>
/// Worker health information.
/// </summary>
public sealed class WorkerHealth
{
    public required string WorkerId { get; init; }
    public required int ActiveTasks { get; init; }
    public required int AvailableCapacity { get; init; }
    public required long MemoryUsageMb { get; init; }
    public required bool IsHealthy { get; init; }
}
