using LaboMax.Shared;
using LaboMax.Shared.Interfaces;
using LaboMax.Shared.Models;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Collections.Concurrent;
using System.Diagnostics;
using Telemetry = LaboMax.Shared.Telemetry;

namespace LaboMax.Core.Health;

/// <summary>
/// Central health monitoring service with self-healing capabilities.
/// </summary>
/// <remarks>
/// Architecture: Monitors component health and triggers recovery actions.
/// Thread Safety: Thread-safe via concurrent collections.
/// </remarks>
public sealed class HealthMonitor : BackgroundService, IHealthMonitor
{
    private readonly ILogger<HealthMonitor> _logger;
    private readonly HealthOptions _options;
    private readonly ConcurrentDictionary<string, ComponentHealth> _componentHealth = new();
    private readonly ConcurrentDictionary<string, CircuitBreakerState> _circuitBreakers = new();
    private readonly List<IHealthCheck> _healthChecks = [];
    private readonly SemaphoreSlim _checkLock = new(1, 1);

    public HealthMonitor(
        ILogger<HealthMonitor> logger,
        IOptions<HealthOptions> options)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
    }

    /// <summary>
    /// Registers a health check.
    /// </summary>
    public void RegisterHealthCheck(IHealthCheck healthCheck)
    {
        ArgumentNullException.ThrowIfNull(healthCheck);
        _healthChecks.Add(healthCheck);
        _logger.LogInformation("Registered health check: {Name}", healthCheck.Name);
    }

    /// <inheritdoc />
    public Task<HealthStatus> GetHealthAsync(CancellationToken ct = default)
    {
        var components = _componentHealth.Values.ToList();
        var circuitBreakers = _circuitBreakers.ToDictionary(
            kvp => kvp.Key,
            kvp => new CircuitBreakerStatus
            {
                State = kvp.Value.State,
                FailureCount = kvp.Value.FailureCount,
                LastFailure = kvp.Value.LastFailure,
                LastSuccess = kvp.Value.LastSuccess,
                NextRetryAt = kvp.Value.NextRetryAt
            });

        var overallState = DetermineOverallState(components, circuitBreakers);
        var process = Process.GetCurrentProcess();
        var uptime = DateTimeOffset.UtcNow - process.StartTime.ToUniversalTime();

        var status = new HealthStatus
        {
            Status = overallState,
            Version = "2.0.0",
            UptimeSeconds = (long)uptime.TotalSeconds,
            Checks = _componentHealth.ToDictionary(kvp => kvp.Key, kvp => kvp.Value),
            Components = components,
            CircuitBreakers = circuitBreakers,
            Timestamp = DateTimeOffset.UtcNow
        };

        return Task.FromResult(status);
    }

    /// <inheritdoc />
    public Task ReportComponentHealthAsync(
        string componentId,
        ComponentHealth health,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(componentId);
        ArgumentNullException.ThrowIfNull(health);

        _componentHealth[componentId] = health with { ReportedAt = DateTimeOffset.UtcNow };

        if (health.State == HealthState.Unhealthy || health.State == HealthState.Degraded)
        {
            _logger.LogWarning(
                "Component {ComponentId} reported {State}: {Message}",
                componentId,
                health.State,
                health.Message);

            // Update circuit breaker
            RecordFailure(componentId);
        }
        else
        {
            RecordSuccess(componentId);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<CircuitBreakerStatus> GetCircuitBreakerStatusAsync(
        string resourceId,
        CancellationToken ct = default)
    {
        if (_circuitBreakers.TryGetValue(resourceId, out var state))
        {
            return Task.FromResult(new CircuitBreakerStatus
            {
                State = state.State,
                FailureCount = state.FailureCount,
                LastFailure = state.LastFailure,
                LastSuccess = state.LastSuccess,
                NextRetryAt = state.NextRetryAt
            });
        }

        return Task.FromResult(new CircuitBreakerStatus
        {
            State = CircuitState.Closed,
            FailureCount = 0
        });
    }

    /// <summary>
    /// Gets all circuit breaker statuses.
    /// </summary>
    public Task<IReadOnlyList<CircuitBreakerStatus>> GetAllCircuitBreakersAsync(CancellationToken ct = default)
    {
        var statuses = _circuitBreakers.Select(kvp => new CircuitBreakerStatus
        {
            ServiceName = kvp.Key,
            State = kvp.Value.State,
            FailureCount = kvp.Value.FailureCount,
            LastFailure = kvp.Value.LastFailure,
            LastSuccess = kvp.Value.LastSuccess,
            NextRetry = kvp.Value.NextRetryAt
        }).ToList();

        return Task.FromResult<IReadOnlyList<CircuitBreakerStatus>>(statuses);
    }

    /// <summary>
    /// Resets a circuit breaker to closed state.
    /// </summary>
    public Task ResetCircuitBreakerAsync(string resourceId, CancellationToken ct = default)
    {
        if (_circuitBreakers.TryGetValue(resourceId, out var state))
        {
            lock (state)
            {
                state.State = CircuitState.Closed;
                state.FailureCount = 0;
                state.NextRetryAt = null;
                _logger.LogInformation("Circuit breaker manually reset for {ResourceId}", resourceId);
            }
        }
        return Task.CompletedTask;
    }

    /// <summary>
    /// Records a failure for circuit breaker.
    /// </summary>
    public void RecordFailure(string resourceId)
    {
        var state = _circuitBreakers.GetOrAdd(resourceId, _ => new CircuitBreakerState());

        lock (state)
        {
            state.FailureCount++;
            state.LastFailure = DateTimeOffset.UtcNow;

            if (state.State == CircuitState.Closed &&
                state.FailureCount >= _options.CircuitBreaker.FailureThreshold)
            {
                state.State = CircuitState.Open;
                state.NextRetryAt = DateTimeOffset.UtcNow.Add(_options.CircuitBreaker.OpenDuration);

                _logger.LogWarning(
                    "Circuit breaker OPENED for {ResourceId} after {Failures} failures",
                    resourceId,
                    state.FailureCount);

                Telemetry.CircuitBreakerTrips.Add(1,
                    new KeyValuePair<string, object?>("resource", resourceId));
            }
        }
    }

    /// <summary>
    /// Records a success for circuit breaker.
    /// </summary>
    public void RecordSuccess(string resourceId)
    {
        if (_circuitBreakers.TryGetValue(resourceId, out var state))
        {
            lock (state)
            {
                state.LastSuccess = DateTimeOffset.UtcNow;

                if (state.State == CircuitState.HalfOpen)
                {
                    state.State = CircuitState.Closed;
                    state.FailureCount = 0;
                    _logger.LogInformation(
                        "Circuit breaker CLOSED for {ResourceId} after successful probe",
                        resourceId);
                }
                else if (state.State == CircuitState.Closed)
                {
                    // Decay failure count on success
                    state.FailureCount = Math.Max(0, state.FailureCount - 1);
                }
            }
        }
    }

    /// <summary>
    /// Checks if a resource is available (circuit breaker allows).
    /// </summary>
    public bool IsResourceAvailable(string resourceId)
    {
        if (!_circuitBreakers.TryGetValue(resourceId, out var state))
        {
            return true;
        }

        lock (state)
        {
            return state.State switch
            {
                CircuitState.Closed => true,
                CircuitState.Open when DateTimeOffset.UtcNow >= state.NextRetryAt =>
                    TransitionToHalfOpen(state, resourceId),
                CircuitState.HalfOpen => true, // Allow probe request
                _ => false
            };
        }
    }

    private bool TransitionToHalfOpen(CircuitBreakerState state, string resourceId)
    {
        state.State = CircuitState.HalfOpen;
        _logger.LogInformation(
            "Circuit breaker HALF-OPEN for {ResourceId}, allowing probe request",
            resourceId);
        return true;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Health monitor started");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await PerformHealthChecksAsync(stoppingToken).ConfigureAwait(false);
                await Task.Delay(_options.CheckInterval, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error during health check cycle");
            }
        }

        _logger.LogInformation("Health monitor stopped");
    }

    private async Task PerformHealthChecksAsync(CancellationToken ct)
    {
        await _checkLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            foreach (var check in _healthChecks)
            {
                try
                {
                    var result = await check.CheckAsync(ct).ConfigureAwait(false);
                    _componentHealth[check.Name] = result;

                    if (result.Status != HealthState.Healthy)
                    {
                        _logger.LogWarning(
                            "Health check {Name} returned {State}: {Description}",
                            check.Name,
                            result.Status,
                            result.Description);

                        if (result.Status == HealthState.Unhealthy)
                        {
                            await TryRecoverAsync(check, result, ct).ConfigureAwait(false);
                        }
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Health check {Name} threw exception", check.Name);
                    _componentHealth[check.Name] = new ComponentHealth
                    {
                        Status = HealthState.Unhealthy,
                        Description = "Health check threw exception",
                        Error = ex.Message,
                        LastChecked = DateTimeOffset.UtcNow
                    };
                }
            }
        }
        finally
        {
            _checkLock.Release();
        }
    }

    private async Task TryRecoverAsync(
        IHealthCheck check,
        ComponentHealth failedHealth,
        CancellationToken ct)
    {
        if (check is not IRecoverableHealthCheck recoverableCheck)
        {
            return;
        }

        _logger.LogInformation("Attempting recovery for {Name}", check.Name);

        try
        {
            var recovered = await recoverableCheck.TryRecoverAsync(ct).ConfigureAwait(false);
            if (recovered)
            {
                _logger.LogInformation("Recovery successful for {Name}", check.Name);
                Telemetry.SelfHealingRecoveries.Add(1,
                    new KeyValuePair<string, object?>("component", check.Name));
            }
            else
            {
                _logger.LogWarning("Recovery failed for {Name}", check.Name);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Recovery threw exception for {Name}", check.Name);
        }
    }

    private static HealthState DetermineOverallState(
        IReadOnlyList<ComponentHealth> components,
        IReadOnlyDictionary<string, CircuitBreakerStatus> circuitBreakers)
    {
        if (components.Any(c => c.Status == HealthState.Unhealthy))
        {
            return HealthState.Unhealthy;
        }

        if (components.Any(c => c.Status == HealthState.Degraded) ||
            circuitBreakers.Values.Any(cb => cb.State != CircuitState.Closed))
        {
            return HealthState.Degraded;
        }

        return HealthState.Healthy;
    }

    private sealed class CircuitBreakerState
    {
        public CircuitState State { get; set; } = CircuitState.Closed;
        public int FailureCount { get; set; }
        public DateTimeOffset? LastFailure { get; set; }
        public DateTimeOffset? LastSuccess { get; set; }
        public DateTimeOffset? NextRetryAt { get; set; }
    }
}

/// <summary>
/// Health check interface.
/// </summary>
public interface IHealthCheck
{
    string Name { get; }
    Task<ComponentHealth> CheckAsync(CancellationToken ct = default);
}

/// <summary>
/// Health check that supports automatic recovery.
/// </summary>
public interface IRecoverableHealthCheck : IHealthCheck
{
    Task<bool> TryRecoverAsync(CancellationToken ct = default);
}

