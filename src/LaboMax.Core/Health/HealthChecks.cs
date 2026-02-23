using LaboMax.Shared.Models;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using System.Diagnostics;
using System.Net.Http;

namespace LaboMax.Core.Health;

/// <summary>
/// Database health check.
/// </summary>
public sealed class DatabaseHealthCheck : IRecoverableHealthCheck
{
    private readonly string _connectionString;
    private readonly ILogger<DatabaseHealthCheck> _logger;

    public string Name => "database";

    public DatabaseHealthCheck(string connectionString, ILogger<DatabaseHealthCheck> logger)
    {
        _connectionString = connectionString ?? throw new ArgumentNullException(nameof(connectionString));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<ComponentHealth> CheckAsync(CancellationToken ct = default)
    {
        var stopwatch = Stopwatch.StartNew();

        try
        {
            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync(ct).ConfigureAwait(false);

            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT 1";
            await command.ExecuteScalarAsync(ct).ConfigureAwait(false);

            stopwatch.Stop();

            return new ComponentHealth
            {
                Status = stopwatch.ElapsedMilliseconds > 1000 ? HealthState.Degraded : HealthState.Healthy,
                Description = $"Database responsive in {stopwatch.ElapsedMilliseconds}ms",
                ResponseTime = stopwatch.Elapsed,
                Data = new Dictionary<string, object>
                {
                    ["response_time_ms"] = (object)stopwatch.ElapsedMilliseconds
                },
                LastChecked = DateTimeOffset.UtcNow
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Database health check failed");
            return new ComponentHealth
            {
                Status = HealthState.Unhealthy,
                Description = "Database health check failed",
                Error = ex.Message,
                LastChecked = DateTimeOffset.UtcNow
            };
        }
    }

    public async Task<bool> TryRecoverAsync(CancellationToken ct = default)
    {
        // Try to reconnect
        try
        {
            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync(ct).ConfigureAwait(false);
            return true;
        }
        catch
        {
            return false;
        }
    }
}

/// <summary>
/// Memory health check.
/// </summary>
public sealed class MemoryHealthCheck : IHealthCheck
{
    private readonly long _warningThresholdMb;
    private readonly long _criticalThresholdMb;

    public string Name => "memory";

    public MemoryHealthCheck(long warningThresholdMb = 1024, long criticalThresholdMb = 2048)
    {
        _warningThresholdMb = warningThresholdMb;
        _criticalThresholdMb = criticalThresholdMb;
    }

    public Task<ComponentHealth> CheckAsync(CancellationToken ct = default)
    {
        var process = Process.GetCurrentProcess();
        var workingSetMb = process.WorkingSet64 / (1024 * 1024);
        var gcMemoryMb = GC.GetTotalMemory(false) / (1024 * 1024);

        var state = workingSetMb >= _criticalThresholdMb
            ? HealthState.Unhealthy
            : workingSetMb >= _warningThresholdMb
                ? HealthState.Degraded
                : HealthState.Healthy;

        return Task.FromResult(new ComponentHealth
        {
            Status = state,
            Description = $"Working set: {workingSetMb}MB, GC heap: {gcMemoryMb}MB",
            Data = new Dictionary<string, object>
            {
                ["working_set_mb"] = (object)workingSetMb,
                ["gc_heap_mb"] = (object)gcMemoryMb,
                ["gen0_collections"] = (object)GC.CollectionCount(0),
                ["gen1_collections"] = (object)GC.CollectionCount(1),
                ["gen2_collections"] = (object)GC.CollectionCount(2)
            },
            LastChecked = DateTimeOffset.UtcNow
        });
    }
}

/// <summary>
/// Disk space health check.
/// </summary>
public sealed class DiskSpaceHealthCheck : IHealthCheck
{
    private readonly string _path;
    private readonly long _warningThresholdGb;
    private readonly long _criticalThresholdGb;

    public string Name => "disk";

    public DiskSpaceHealthCheck(
        string path,
        long warningThresholdGb = 10,
        long criticalThresholdGb = 1)
    {
        _path = path;
        _warningThresholdGb = warningThresholdGb;
        _criticalThresholdGb = criticalThresholdGb;
    }

    public Task<ComponentHealth> CheckAsync(CancellationToken ct = default)
    {
        var driveInfo = new DriveInfo(Path.GetPathRoot(_path) ?? "C:");
        var freeGb = driveInfo.AvailableFreeSpace / (1024 * 1024 * 1024);
        var totalGb = driveInfo.TotalSize / (1024 * 1024 * 1024);
        var usedPercent = 100.0 - (freeGb * 100.0 / totalGb);

        var state = freeGb <= _criticalThresholdGb
            ? HealthState.Unhealthy
            : freeGb <= _warningThresholdGb
                ? HealthState.Degraded
                : HealthState.Healthy;

        return Task.FromResult(new ComponentHealth
        {
            Status = state,
            Description = $"Free: {freeGb}GB / {totalGb}GB ({usedPercent:F1}% used)",
            Data = new Dictionary<string, object>
            {
                ["free_gb"] = (object)freeGb,
                ["total_gb"] = (object)totalGb,
                ["used_percent"] = (object)usedPercent
            },
            LastChecked = DateTimeOffset.UtcNow
        });
    }
}

/// <summary>
/// LLM provider health check.
/// </summary>
public sealed class LlmProviderHealthCheck : IHealthCheck
{
    private readonly string _providerId;
    private readonly string _healthEndpoint;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<LlmProviderHealthCheck> _logger;

    public string Name => $"llm.{_providerId}";

    public LlmProviderHealthCheck(
        string providerId,
        string healthEndpoint,
        IHttpClientFactory httpClientFactory,
        ILogger<LlmProviderHealthCheck> logger)
    {
        _providerId = providerId;
        _healthEndpoint = healthEndpoint;
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    public async Task<ComponentHealth> CheckAsync(CancellationToken ct = default)
    {
        var stopwatch = Stopwatch.StartNew();

        try
        {
            using var client = _httpClientFactory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(10);

            var response = await client.GetAsync(_healthEndpoint, ct).ConfigureAwait(false);
            stopwatch.Stop();

            var state = response.IsSuccessStatusCode
                ? stopwatch.ElapsedMilliseconds > 5000 ? HealthState.Degraded : HealthState.Healthy
                : HealthState.Unhealthy;

            return new ComponentHealth
            {
                Status = state,
                Description = $"Provider {_providerId}: {(int)response.StatusCode} in {stopwatch.ElapsedMilliseconds}ms",
                ResponseTime = stopwatch.Elapsed,
                Data = new Dictionary<string, object>
                {
                    ["response_time_ms"] = (object)stopwatch.ElapsedMilliseconds,
                    ["status_code"] = (object)(int)response.StatusCode
                },
                LastChecked = DateTimeOffset.UtcNow
            };
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            _logger.LogWarning(ex, "LLM provider {ProviderId} health check failed", _providerId);

            return new ComponentHealth
            {
                Status = HealthState.Unhealthy,
                Description = $"Provider {_providerId} unreachable",
                Error = ex.Message,
                LastChecked = DateTimeOffset.UtcNow
            };
        }
    }
}

/// <summary>
/// Thread pool health check.
/// </summary>
public sealed class ThreadPoolHealthCheck : IHealthCheck
{
    public string Name => "threadpool";

    public Task<ComponentHealth> CheckAsync(CancellationToken ct = default)
    {
        ThreadPool.GetAvailableThreads(out var workerAvailable, out var ioAvailable);
        ThreadPool.GetMaxThreads(out var workerMax, out var ioMax);

        var workerUtilization = 100.0 - (workerAvailable * 100.0 / workerMax);
        var ioUtilization = 100.0 - (ioAvailable * 100.0 / ioMax);

        var state = workerUtilization > 90 || ioUtilization > 90
            ? HealthState.Degraded
            : HealthState.Healthy;

        return Task.FromResult(new ComponentHealth
        {
            Status = state,
            Description = $"Worker threads: {workerMax - workerAvailable}/{workerMax}, IO threads: {ioMax - ioAvailable}/{ioMax}",
            Data = new Dictionary<string, object>
            {
                ["worker_available"] = (object)workerAvailable,
                ["worker_max"] = (object)workerMax,
                ["worker_utilization"] = (object)workerUtilization,
                ["io_available"] = (object)ioAvailable,
                ["io_max"] = (object)ioMax,
                ["io_utilization"] = (object)ioUtilization
            },
            LastChecked = DateTimeOffset.UtcNow
        });
    }
}
