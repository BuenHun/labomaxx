using LaboMax.Shared.Models;
using LaboMax.Shared.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using System.Diagnostics;
using System.Reflection;
using MsHealthStatus = Microsoft.Extensions.Diagnostics.HealthChecks.HealthStatus;

namespace LaboMax.Core.Api;

/// <summary>
/// API controller for health checks and metrics.
/// </summary>
[ApiController]
[Route("api/v1/[controller]")]
[Produces("application/json")]
public sealed class HealthController : ControllerBase
{
    private readonly IHealthMonitor _healthMonitor;
    private readonly IMetricsCollector _metricsCollector;
    private static readonly DateTimeOffset _startTime = DateTimeOffset.UtcNow;

    public HealthController(
        IHealthMonitor healthMonitor,
        IMetricsCollector metricsCollector)
    {
        _healthMonitor = healthMonitor;
        _metricsCollector = metricsCollector;
    }

    /// <summary>
    /// Simple liveness probe.
    /// </summary>
    /// <returns>OK if the service is alive</returns>
    [HttpGet("live")]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public IActionResult Live()
    {
        return Ok(new { status = "alive", timestamp = DateTimeOffset.UtcNow });
    }

    /// <summary>
    /// Readiness probe with health checks.
    /// </summary>
    /// <param name="ct">Cancellation token</param>
    /// <returns>Health check results</returns>
    [HttpGet("ready")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(ReadinessResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ReadinessResponse), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Ready(CancellationToken ct = default)
    {
        var healthStatus = await _healthMonitor.GetHealthAsync(ct);

        var response = new ReadinessResponse
        {
            Status = healthStatus.Status.ToString(),
            TotalDuration = TimeSpan.FromSeconds(1),
            Checks = healthStatus.Checks.Select(e => new HealthCheckResult
            {
                Name = e.Key,
                Status = e.Value.Status.ToString(),
                Description = e.Value.Description,
                Duration = e.Value.ResponseTime ?? TimeSpan.Zero,
                Exception = e.Value.Error,
                Data = e.Value.Data?.ToDictionary(
                    kvp => kvp.Key,
                    kvp => kvp.Value?.ToString())
            }).ToList()
        };

        return healthStatus.Status == HealthState.Healthy
            ? Ok(response)
            : StatusCode(StatusCodes.Status503ServiceUnavailable, response);
    }

    /// <summary>
    /// Detailed health status.
    /// </summary>
    /// <param name="ct">Cancellation token</param>
    /// <returns>Detailed health information</returns>
    [HttpGet]
    [Authorize]
    [ProducesResponseType(typeof(DetailedHealthResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetDetailedHealth(CancellationToken ct = default)
    {
        var healthStatus = await _healthMonitor.GetHealthAsync(ct);
        var process = Process.GetCurrentProcess();
        var assembly = Assembly.GetExecutingAssembly();

        var response = new DetailedHealthResponse
        {
            Status = healthStatus.Status.ToString(),
            Version = healthStatus.Version,
            Uptime = DateTimeOffset.UtcNow - _startTime,
            Timestamp = DateTimeOffset.UtcNow,
            System = new SystemInfo
            {
                MachineName = Environment.MachineName,
                OsVersion = Environment.OSVersion.ToString(),
                ProcessorCount = Environment.ProcessorCount,
                ClrVersion = Environment.Version.ToString()
            },
            Process = new ProcessInfo
            {
                Id = process.Id,
                MemoryUsedMb = process.WorkingSet64 / (1024 * 1024),
                ThreadCount = process.Threads.Count,
                HandleCount = process.HandleCount,
                CpuTime = process.TotalProcessorTime
            },
            Checks = healthStatus.Checks.Select(e => new HealthCheckResult
            {
                Name = e.Key,
                Status = e.Value.Status.ToString(),
                Description = e.Value.Description,
                Duration = e.Value.ResponseTime ?? TimeSpan.Zero,
                Data = e.Value.Data?.ToDictionary(
                    kvp => kvp.Key,
                    kvp => kvp.Value?.ToString())
            }).ToList()
        };

        return Ok(response);
    }

    /// <summary>
    /// Get circuit breaker status for all resources.
    /// </summary>
    /// <param name="ct">Cancellation token</param>
    /// <returns>Circuit breaker statuses</returns>
    [HttpGet("circuits")]
    [Authorize]
    [ProducesResponseType(typeof(IReadOnlyList<CircuitBreakerInfo>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetCircuitBreakers(CancellationToken ct = default)
    {
        var circuits = await _healthMonitor.GetAllCircuitBreakersAsync(ct);
        return Ok(circuits);
    }

    /// <summary>
    /// Get circuit breaker status for a specific resource.
    /// </summary>
    /// <param name="resourceId">Resource identifier</param>
    /// <param name="ct">Cancellation token</param>
    /// <returns>Circuit breaker status</returns>
    [HttpGet("circuits/{resourceId}")]
    [Authorize]
    [ProducesResponseType(typeof(CircuitBreakerStatus), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetCircuitBreaker(string resourceId, CancellationToken ct = default)
    {
        var status = await _healthMonitor.GetCircuitBreakerStatusAsync(resourceId);

        if (status == null)
            return NotFound(CreateProblemDetails("NOT_FOUND", $"Circuit breaker for '{resourceId}' not found"));

        return Ok(status);
    }

    /// <summary>
    /// Reset a circuit breaker.
    /// </summary>
    /// <param name="resourceId">Resource identifier</param>
    /// <param name="ct">Cancellation token</param>
    /// <returns>No content on success</returns>
    [HttpPost("circuits/{resourceId}/reset")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> ResetCircuitBreaker(string resourceId, CancellationToken ct = default)
    {
        await _healthMonitor.ResetCircuitBreakerAsync(resourceId);
        return NoContent();
    }

    /// <summary>
    /// Get current metrics.
    /// </summary>
    /// <param name="ct">Cancellation token</param>
    /// <returns>Current metrics</returns>
    [HttpGet("metrics")]
    [Authorize]
    [ProducesResponseType(typeof(MetricsResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetMetrics(CancellationToken ct = default)
    {
        var metrics = await _metricsCollector.GetCurrentMetricsAsync(ct);
        return Ok(metrics);
    }

    /// <summary>
    /// Get metrics in Prometheus format.
    /// </summary>
    /// <param name="ct">Cancellation token</param>
    /// <returns>Prometheus-formatted metrics</returns>
    [HttpGet("metrics/prometheus")]
    [AllowAnonymous]
    [Produces("text/plain")]
    [ProducesResponseType(typeof(string), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetPrometheusMetrics(CancellationToken ct = default)
    {
        var metrics = await _metricsCollector.GetPrometheusMetricsAsync(ct);
        return Content(metrics, "text/plain; version=0.0.4");
    }

    private static ProblemDetails CreateProblemDetails(string code, string detail)
    {
        return new ProblemDetails
        {
            Type = $"https://labomax.local/errors/{code.ToLowerInvariant()}",
            Title = code,
            Detail = detail
        };
    }
}

#region Response Models

public sealed record ReadinessResponse
{
    public required string Status { get; init; }
    public TimeSpan TotalDuration { get; init; }
    public IReadOnlyList<HealthCheckResult> Checks { get; init; } = [];
}

public sealed record HealthCheckResult
{
    public required string Name { get; init; }
    public required string Status { get; init; }
    public string? Description { get; init; }
    public TimeSpan Duration { get; init; }
    public string? Exception { get; init; }
    public Dictionary<string, string?>? Data { get; init; }
}

public sealed record DetailedHealthResponse
{
    public required string Status { get; init; }
    public required string Version { get; init; }
    public TimeSpan Uptime { get; init; }
    public DateTimeOffset Timestamp { get; init; }
    public required SystemInfo System { get; init; }
    public required ProcessInfo Process { get; init; }
    public IReadOnlyList<HealthCheckResult> Checks { get; init; } = [];
}

public sealed record SystemInfo
{
    public required string MachineName { get; init; }
    public required string OsVersion { get; init; }
    public int ProcessorCount { get; init; }
    public required string ClrVersion { get; init; }
}

public sealed record ProcessInfo
{
    public int Id { get; init; }
    public long MemoryUsedMb { get; init; }
    public int ThreadCount { get; init; }
    public int HandleCount { get; init; }
    public TimeSpan CpuTime { get; init; }
}

public sealed record CircuitBreakerInfo
{
    public required string ResourceId { get; init; }
    public CircuitState State { get; init; }
    public int FailureCount { get; init; }
    public DateTimeOffset? LastFailure { get; init; }
    public DateTimeOffset? OpenedAt { get; init; }
    public DateTimeOffset? NextRetryAt { get; init; }
}

public sealed record MetricsResponse
{
    public DateTimeOffset Timestamp { get; init; }
    public JobMetrics Jobs { get; init; } = new();
    public QueueMetrics Queue { get; init; } = new();
    public LlmMetrics Llm { get; init; } = new();
    public PluginMetrics Plugins { get; init; } = new();
}

public sealed record JobMetrics
{
    public int Active { get; init; }
    public int Pending { get; init; }
    public int Completed { get; init; }
    public int Failed { get; init; }
    public double AverageDurationMs { get; init; }
    public double SuccessRate { get; init; }
}

public sealed record QueueMetrics
{
    public int Depth { get; init; }
    public double ProcessingRate { get; init; }
    public double AverageLatencyMs { get; init; }
    public int DeadLetterCount { get; init; }
}

public sealed record LlmMetrics
{
    public int TotalRequests { get; init; }
    public int SuccessfulRequests { get; init; }
    public int FailedRequests { get; init; }
    public double AverageLatencyMs { get; init; }
    public double TotalTokensUsed { get; init; }
    public decimal EstimatedCost { get; init; }
    public Dictionary<string, ProviderMetrics> ByProvider { get; init; } = new();
}

public sealed record ProviderMetrics
{
    public int Requests { get; init; }
    public int Failures { get; init; }
    public double AverageLatencyMs { get; init; }
    public bool IsHealthy { get; init; }
}

public sealed record PluginMetrics
{
    public int TotalPlugins { get; init; }
    public int ActivePlugins { get; init; }
    public int TotalExecutions { get; init; }
    public int FailedExecutions { get; init; }
    public Dictionary<string, PluginExecutionMetrics> ByPlugin { get; init; } = new();
}

public sealed record PluginExecutionMetrics
{
    public int Executions { get; init; }
    public int Failures { get; init; }
    public double AverageLatencyMs { get; init; }
}

#endregion

#region Interface Stubs

public interface IMetricsCollector
{
    Task<MetricsResponse> GetCurrentMetricsAsync(CancellationToken ct = default);
    Task<string> GetPrometheusMetricsAsync(CancellationToken ct = default);
}

#endregion
