using System.Text.Json.Serialization;

namespace LaboMax.Shared.Models;

/// <summary>
/// Represents an audit event for tracking all system operations.
/// </summary>
public sealed record AuditEvent
{
    /// <summary>
    /// Unique identifier for this audit event.
    /// </summary>
    public required Guid Id { get; init; }

    /// <summary>
    /// Timestamp when the event occurred.
    /// </summary>
    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>
    /// Type of the audit event.
    /// </summary>
    public required AuditEventType EventType { get; init; }

    /// <summary>
    /// Severity level of the event.
    /// </summary>
    public AuditSeverity Severity { get; init; } = AuditSeverity.Info;

    /// <summary>
    /// Source component that generated the event.
    /// </summary>
    public required string Source { get; init; }

    /// <summary>
    /// Human-readable description of the event.
    /// </summary>
    public required string Description { get; init; }

    /// <summary>
    /// Associated job ID, if applicable.
    /// </summary>
    public JobId? JobId { get; init; }

    /// <summary>
    /// Associated step ID, if applicable.
    /// </summary>
    public StepId? StepId { get; init; }

    /// <summary>
    /// Plugin ID involved in the event.
    /// </summary>
    public string? PluginId { get; init; }

    /// <summary>
    /// Action name being performed.
    /// </summary>
    public string? ActionName { get; init; }

    /// <summary>
    /// Hash of input data (not the actual data for security).
    /// </summary>
    public string? InputHash { get; init; }

    /// <summary>
    /// Hash of output data (not the actual data for security).
    /// </summary>
    public string? OutputHash { get; init; }

    /// <summary>
    /// Duration of the operation in milliseconds.
    /// </summary>
    public long? DurationMs { get; init; }

    /// <summary>
    /// Whether the operation was successful.
    /// </summary>
    public bool IsSuccess { get; init; } = true;

    /// <summary>
    /// Error code if the operation failed.
    /// </summary>
    public string? ErrorCode { get; init; }

    /// <summary>
    /// Error message if the operation failed.
    /// </summary>
    public string? ErrorMessage { get; init; }

    /// <summary>
    /// Distributed trace ID for correlation.
    /// </summary>
    public string? TraceId { get; init; }

    /// <summary>
    /// Span ID within the trace.
    /// </summary>
    public string? SpanId { get; init; }

    /// <summary>
    /// Additional metadata.
    /// </summary>
    public IReadOnlyDictionary<string, object>? Metadata { get; init; }

    /// <summary>
    /// Hash of the previous audit event for tamper detection (Merkle chain).
    /// </summary>
    public string? PreviousEventHash { get; init; }

    /// <summary>
    /// Hash of this event for Merkle chain.
    /// </summary>
    public string? EventHash { get; init; }
}

/// <summary>
/// Types of audit events.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AuditEventType
{
    // Job lifecycle
    JobCreated,
    JobStarted,
    JobCompleted,
    JobFailed,
    JobCancelled,
    JobRetried,

    // Workflow/Step lifecycle
    StepStarted,
    StepCompleted,
    StepFailed,
    StepRolledBack,
    StepSkipped,

    // Plugin operations
    PluginLoaded,
    PluginUnloaded,
    PluginActionInvoked,
    PluginActionCompleted,
    PluginActionFailed,

    // LLM operations
    LlmRequestSent,
    LlmResponseReceived,
    LlmError,
    LlmPromptInjectionDetected,
    LlmHallucinationDetected,

    // Security events
    Security,  // Generic security event
    SecurityViolation,
    PermissionDenied,
    AuthenticationFailed,
    PrivilegeEscalation,
    SecretAccessed,

    // System events
    System,  // Generic system event
    ServiceStarted,
    ServiceStopped,
    HealthCheckFailed,
    CircuitBreakerOpened,
    CircuitBreakerClosed,
    ResourceExhausted,

    // User events
    UserCommandReceived,
    UserFeedbackReceived,
    SettingsChanged,

    // Data events
    DataMigrationStarted,
    DataMigrationCompleted,
    BackupCreated,
    BackupRestored
}

/// <summary>
/// Severity levels for audit events.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AuditSeverity
{
    Trace,
    Debug,
    Info,
    Warning,
    Error,
    Critical
}

/// <summary>
/// Query for searching audit events.
/// </summary>
public sealed record AuditQuery
{
    public DateTimeOffset? Since { get; init; }
    public DateTimeOffset? Until { get; init; }
    public IReadOnlyList<AuditEventType>? EventTypes { get; init; }
    public AuditSeverity? MinSeverity { get; init; }
    public string? Source { get; init; }
    public JobId? JobId { get; init; }
    public string? PluginId { get; init; }
    public string? TraceId { get; init; }
    public int Limit { get; init; } = 100;
    public int Offset { get; init; } = 0;
}

/// <summary>
/// Audit log statistics.
/// </summary>
public sealed record AuditStats
{
    public required DateTimeOffset Since { get; init; }
    public required int TotalCount { get; init; }
    public required IReadOnlyDictionary<AuditEventType, int> EventTypeCounts { get; init; }
    public required IReadOnlyDictionary<AuditSeverity, int> SeverityCounts { get; init; }
}
