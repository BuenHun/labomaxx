namespace LaboMax.Core;

/// <summary>
/// Core service configuration options.
/// </summary>
public sealed class CoreOptions
{
    /// <summary>
    /// Maximum concurrent jobs to process.
    /// </summary>
    public int MaxConcurrentJobs { get; set; } = 5;

    /// <summary>
    /// Job polling interval in milliseconds.
    /// </summary>
    public int JobPollingIntervalMs { get; set; } = 1000;

    /// <summary>
    /// Maximum job retries.
    /// </summary>
    public int MaxJobRetries { get; set; } = 3;

    /// <summary>
    /// Default job timeout in seconds.
    /// </summary>
    public int DefaultJobTimeoutSeconds { get; set; } = 3600;

    /// <summary>
    /// Enable debug mode.
    /// </summary>
    public bool DebugMode { get; set; }

    /// <summary>
    /// Data directory path.
    /// </summary>
    public string DataDirectory { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "LaboMax");

    /// <summary>
    /// Plugin directory path.
    /// </summary>
    public string PluginDirectory { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "LaboMax", "plugins");
}

/// <summary>
/// LLM configuration options.
/// </summary>
public sealed class LlmOptions
{
    /// <summary>
    /// Default provider to use.
    /// </summary>
    public string DefaultProvider { get; set; } = "openai";

    /// <summary>
    /// Default model ID.
    /// </summary>
    public string DefaultModel { get; set; } = "gpt-4o";

    /// <summary>
    /// Daily token limit.
    /// </summary>
    public int DailyTokenLimit { get; set; } = 1_000_000;

    /// <summary>
    /// Monthly cost limit in USD.
    /// </summary>
    public decimal MonthlyCostLimitUsd { get; set; } = 50m;

    /// <summary>
    /// Per-task token limit.
    /// </summary>
    public int PerTaskTokenLimit { get; set; } = 10_000;

    /// <summary>
    /// Default timeout in milliseconds.
    /// </summary>
    public int DefaultTimeoutMs { get; set; } = 60000;

    /// <summary>
    /// Enable prompt caching.
    /// </summary>
    public bool EnablePromptCache { get; set; } = true;

    /// <summary>
    /// Cache TTL in minutes.
    /// </summary>
    public int CacheTtlMinutes { get; set; } = 60;

    /// <summary>
    /// Provider configurations.
    /// </summary>
    public Dictionary<string, LlmProviderOptions> Providers { get; set; } = new();
}

/// <summary>
/// LLM provider configuration.
/// </summary>
public sealed class LlmProviderOptions
{
    /// <summary>
    /// Base URL for the provider API.
    /// </summary>
    public string? BaseUrl { get; set; }

    /// <summary>
    /// API key secret name (retrieved from secrets manager).
    /// </summary>
    public string? ApiKeySecret { get; set; }

    /// <summary>
    /// Whether this provider is enabled.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Priority (lower = higher priority).
    /// </summary>
    public int Priority { get; set; } = 100;

    /// <summary>
    /// Whether this is a local provider.
    /// </summary>
    public bool IsLocal { get; set; }

    /// <summary>
    /// Default model ID for this provider.
    /// </summary>
    public string? DefaultModel { get; set; }

    /// <summary>
    /// Rate limit per minute.
    /// </summary>
    public int? RateLimitPerMinute { get; set; }

    /// <summary>
    /// Timeout in milliseconds.
    /// </summary>
    public int TimeoutMs { get; set; } = 60000;
}

/// <summary>
/// Security configuration options.
/// </summary>
public sealed class SecurityOptions
{
    /// <summary>
    /// Enable Zero Trust mode.
    /// </summary>
    public bool EnableZeroTrust { get; set; } = true;

    /// <summary>
    /// Require plugin signatures.
    /// </summary>
    public bool RequirePluginSignatures { get; set; } = true;

    /// <summary>
    /// Enable LLM Firewall.
    /// </summary>
    public bool EnableLlmFirewall { get; set; } = true;

    /// <summary>
    /// Use mutual TLS for component authentication.
    /// </summary>
    public bool UseMtls { get; set; } = false;

    /// <summary>
    /// Token signing key for component authentication.
    /// </summary>
    public string? TokenSigningKey { get; set; }

    /// <summary>
    /// Daily budget configuration for safety operations.
    /// </summary>
    public DailyBudgetConfig DailyBudget { get; set; } = new();

    /// <summary>
    /// Safety budget configuration.
    /// </summary>
    public SafetyBudgetOptions SafetyBudget { get; set; } = new();

    /// <summary>
    /// Allowed network hosts for plugins.
    /// </summary>
    public List<string> AllowedNetworkHosts { get; set; } = [];
}

/// <summary>
/// Safety budget options.
/// </summary>
public sealed class SafetyBudgetOptions
{
    public int MaxFileDeletionsPerDay { get; set; } = 100;
    public int MaxEmailSendsPerHour { get; set; } = 50;
    public int MaxApiMutationsPerMinute { get; set; } = 100;
    public decimal MaxCostPerOperation { get; set; } = 10m;
    public bool RequireApprovalForHighRisk { get; set; } = true;
    public bool RequireApprovalForCriticalRisk { get; set; } = true;
}

/// <summary>
/// Health monitoring options.
/// </summary>
public sealed class HealthOptions
{
    /// <summary>
    /// Health check interval in seconds.
    /// </summary>
    public int CheckIntervalSeconds { get; set; } = 30;

    /// <summary>
    /// Health check interval as TimeSpan.
    /// </summary>
    public TimeSpan CheckInterval => TimeSpan.FromSeconds(CheckIntervalSeconds);

    /// <summary>
    /// Circuit breaker configuration.
    /// </summary>
    public CircuitBreakerOptions CircuitBreaker { get; set; } = new();

    /// <summary>
    /// Circuit breaker failure threshold.
    /// </summary>
    public int CircuitBreakerFailureThreshold { get; set; } = 5;

    /// <summary>
    /// Circuit breaker open duration in seconds.
    /// </summary>
    public int CircuitBreakerOpenDurationSeconds { get; set; } = 30;

    /// <summary>
    /// Memory pressure threshold (percentage).
    /// </summary>
    public int MemoryPressureThresholdPercent { get; set; } = 80;

    /// <summary>
    /// Deadlock detection timeout in minutes.
    /// </summary>
    public int DeadlockTimeoutMinutes { get; set; } = 5;

    /// <summary>
    /// Enable self-healing for health checks.
    /// </summary>
    public bool EnableSelfHealing { get; set; } = true;

    /// <summary>
    /// Auto-restart on failure.
    /// </summary>
    public bool EnableAutoRestart { get; set; } = true;

    /// <summary>
    /// Maximum restarts per minute.
    /// </summary>
    public int MaxRestartsPerMinute { get; set; } = 3;
}

/// <summary>
/// Circuit breaker configuration options.
/// </summary>
public sealed class CircuitBreakerOptions
{
    public int FailureThreshold { get; set; } = 5;
    public TimeSpan OpenDuration { get; set; } = TimeSpan.FromSeconds(30);
    public TimeSpan HalfOpenTimeout { get; set; } = TimeSpan.FromSeconds(10);
}

/// <summary>
/// Database configuration options.
/// </summary>
public sealed class DatabaseOptions
{
    /// <summary>
    /// SQLite connection string.
    /// </summary>
    public string ConnectionString { get; set; } = $"Data Source={Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "LaboMax", "labomax.db")}";

    /// <summary>
    /// Enable WAL mode.
    /// </summary>
    public bool EnableWalMode { get; set; } = true;

    /// <summary>
    /// Backup interval in hours.
    /// </summary>
    public int BackupIntervalHours { get; set; } = 24;

    /// <summary>
    /// Audit log retention days.
    /// </summary>
    public int AuditLogRetentionDays { get; set; } = 90;

    /// <summary>
    /// Completed job retention days.
    /// </summary>
    public int CompletedJobRetentionDays { get; set; } = 30;

    /// <summary>
    /// Default maximum retries for queue messages.
    /// </summary>
    public int DefaultMaxRetries { get; set; } = 3;
}

/// <summary>
/// Daily budget configuration.
/// </summary>
public sealed class DailyBudgetConfig
{
    public int LowRisk { get; set; } = 1000;
    public int MediumRisk { get; set; } = 100;
    public int HighRisk { get; set; } = 10;
    public int CriticalRisk { get; set; } = 3;
}
