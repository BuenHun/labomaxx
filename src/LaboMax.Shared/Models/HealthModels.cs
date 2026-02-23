using System.Text.Json.Serialization;

namespace LaboMax.Shared.Models;

/// <summary>
/// Overall system health status.
/// </summary>
public sealed record HealthStatus
{
    public required HealthState Status { get; init; }
    public HealthState State { get => Status; init => Status = value; }
    public required string Version { get; init; }
    public required long UptimeSeconds { get; init; }
    public TimeSpan Uptime { get => TimeSpan.FromSeconds(UptimeSeconds); init => UptimeSeconds = (long)value.TotalSeconds; }
    public required IReadOnlyDictionary<string, ComponentHealth> Checks { get; init; }
    public IReadOnlyList<ComponentHealth> Components { get; init; } = [];
    public IReadOnlyDictionary<string, CircuitBreakerStatus> CircuitBreakers { get; init; } = new Dictionary<string, CircuitBreakerStatus>();
    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset CheckedAt { get => Timestamp; init => Timestamp = value; }
}

/// <summary>
/// Health state enumeration.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum HealthState
{
    Healthy,
    Degraded,
    Unhealthy
}

/// <summary>
/// Health status of a specific component.
/// </summary>
public sealed record ComponentHealth
{
    public required HealthState Status { get; init; }
    public HealthState State { get => Status; init => Status = value; }
    public string? Description { get; init; }
    public string? Message { get => Description; init => Description = value; }
    public TimeSpan? ResponseTime { get; init; }
    public IReadOnlyDictionary<string, object>? Data { get; init; }
    public string? Error { get; init; }
    public DateTimeOffset LastChecked { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset ReportedAt { get => LastChecked; init => LastChecked = value; }
}

/// <summary>
/// Circuit breaker state.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CircuitState
{
    Closed,    // Normal operation
    Open,      // Failing, rejecting requests
    HalfOpen   // Testing if service recovered
}

/// <summary>
/// Circuit breaker status.
/// </summary>
public sealed record CircuitBreakerStatus
{
    public string ServiceName { get; init; } = string.Empty;
    public required CircuitState State { get; init; }
    public int FailureCount { get; init; }
    public int SuccessCount { get; init; }
    public DateTimeOffset? LastFailure { get; init; }
    public DateTimeOffset? LastSuccess { get; init; }
    public DateTimeOffset? NextRetry { get; init; }
    public DateTimeOffset? NextRetryAt { get => NextRetry; init => NextRetry = value; }
    public TimeSpan? OpenDuration { get; init; }
}

/// <summary>
/// Configuration for circuit breaker.
/// </summary>
public sealed record CircuitBreakerConfig
{
    /// <summary>
    /// Number of failures before opening the circuit.
    /// </summary>
    public int FailureThreshold { get; init; } = 5;

    /// <summary>
    /// Duration to keep circuit open before testing.
    /// </summary>
    public TimeSpan OpenDuration { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Number of successful requests to close the circuit.
    /// </summary>
    public int SuccessThreshold { get; init; } = 3;

    /// <summary>
    /// Time window for counting failures.
    /// </summary>
    public TimeSpan SamplingDuration { get; init; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Minimum number of requests before evaluating.
    /// </summary>
    public int MinimumThroughput { get; init; } = 10;
}

/// <summary>
/// Resource usage metrics.
/// </summary>
public sealed record ResourceMetrics
{
    public required double CpuPercent { get; init; }
    public required long MemoryUsedBytes { get; init; }
    public required long MemoryTotalBytes { get; init; }
    public double MemoryPercent => (double)MemoryUsedBytes / MemoryTotalBytes * 100;
    public required long DiskUsedBytes { get; init; }
    public required long DiskTotalBytes { get; init; }
    public double DiskPercent => (double)DiskUsedBytes / DiskTotalBytes * 100;
    public int ActiveThreads { get; init; }
    public int PendingJobs { get; init; }
    public int RunningJobs { get; init; }
    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Self-healing action types.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SelfHealingAction
{
    Restart,
    ClearCache,
    ReconnectDatabase,
    ReloadPlugin,
    KillStuckProcess,
    RollbackConfig,
    EvictMemory,
    ResetCircuitBreaker
}

/// <summary>
/// Self-healing event record.
/// </summary>
public sealed record SelfHealingEvent
{
    public required Guid Id { get; init; }
    public required SelfHealingAction Action { get; init; }
    public required string Reason { get; init; }
    public required string Target { get; init; }
    public required DateTimeOffset Timestamp { get; init; }
    public bool Success { get; init; }
    public string? Error { get; init; }
    public TimeSpan Duration { get; init; }
}

/// <summary>
/// Safety budget configuration.
/// </summary>
public sealed record SafetyBudgetConfig
{
    /// <summary>
    /// Maximum file deletions per day.
    /// </summary>
    public int MaxFileDeletionsPerDay { get; init; } = 100;

    /// <summary>
    /// Maximum email sends per hour.
    /// </summary>
    public int MaxEmailSendsPerHour { get; init; } = 50;

    /// <summary>
    /// Maximum API mutations per minute.
    /// </summary>
    public int MaxApiMutationsPerMinute { get; init; } = 100;

    /// <summary>
    /// Maximum cost (USD) per operation.
    /// </summary>
    public decimal MaxCostPerOperation { get; init; } = 10m;

    /// <summary>
    /// Require approval for high-risk operations.
    /// </summary>
    public bool RequireApprovalForHighRisk { get; init; } = true;

    /// <summary>
    /// Require approval for critical-risk operations.
    /// </summary>
    public bool RequireApprovalForCriticalRisk { get; init; } = true;
}

/// <summary>
/// Safety budget status.
/// </summary>
public sealed record SafetyBudgetStatus
{
    public required SafetyBudgetConfig Config { get; init; }
    public int FileDeletionsToday { get; init; }
    public int EmailSendsThisHour { get; init; }
    public int ApiMutationsThisMinute { get; init; }
    public decimal TotalCostToday { get; init; }
    public DateTimeOffset LastReset { get; init; }
}
