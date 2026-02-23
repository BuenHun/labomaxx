using System.Text.Json.Serialization;

namespace LaboMax.Shared.Models;

/// <summary>
/// Plugin manifest describing a plugin's capabilities and requirements.
/// </summary>
public sealed record PluginManifest
{
    /// <summary>
    /// Unique identifier (reverse domain notation, e.g., "com.labomax.slack").
    /// </summary>
    public required string Id { get; init; }

    /// <summary>
    /// Display name for the plugin.
    /// </summary>
    public required string DisplayName { get; init; }

    /// <summary>
    /// Plugin version (semver).
    /// </summary>
    public required string Version { get; init; }

    /// <summary>
    /// Description of what the plugin does.
    /// </summary>
    public string? Description { get; init; }

    /// <summary>
    /// Author information.
    /// </summary>
    public string? Author { get; init; }

    /// <summary>
    /// Minimum core version required.
    /// </summary>
    public string? MinCoreVersion { get; init; }

    /// <summary>
    /// Plugin capabilities.
    /// </summary>
    public IReadOnlyList<PluginCapability> Capabilities { get; init; } = [];

    /// <summary>
    /// Required permissions.
    /// </summary>
    public IReadOnlyList<PluginPermission> Permissions { get; init; } = [];

    /// <summary>
    /// Available actions.
    /// </summary>
    public IReadOnlyList<ActionDefinition> Actions { get; init; } = [];

    /// <summary>
    /// Available triggers.
    /// </summary>
    public IReadOnlyList<TriggerDefinition>? Triggers { get; init; }

    /// <summary>
    /// Health check configuration.
    /// </summary>
    public HealthCheckConfig? HealthCheck { get; init; }

    /// <summary>
    /// Configuration schema.
    /// </summary>
    public string? ConfigSchema { get; init; }

    /// <summary>
    /// Icon path (relative to plugin directory).
    /// </summary>
    public string? IconPath { get; init; }

    /// <summary>
    /// Plugin tags for categorization.
    /// </summary>
    public IReadOnlyList<string>? Tags { get; init; }
}

/// <summary>
/// Plugin capability types.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PluginCapability
{
    Connector,   // Connects to external service
    Trigger,     // Can initiate workflows
    Action,      // Can execute actions
    Transform,   // Transforms data
    Analysis     // Analyzes content (OCR, ASR, etc.)
}

/// <summary>
/// Permission required by a plugin.
/// </summary>
public sealed record PluginPermission
{
    public required PermissionType Type { get; init; }
    public required string Resource { get; init; }
    public string? Justification { get; init; }
}

/// <summary>
/// Types of permissions.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PermissionType
{
    Network,     // network:api.slack.com
    FileRead,    // file:read:/path
    FileWrite,   // file:write:/path
    Process,     // process:execute
    Registry,    // registry:read
    Clipboard,   // clipboard:read|write
    Screen,      // screen:capture
    Input,       // input:keyboard|mouse
    Notification // notification:show
}

/// <summary>
/// Definition of an action a plugin can perform.
/// </summary>
public sealed record ActionDefinition
{
    /// <summary>
    /// Action name (unique within plugin).
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// Human-readable description.
    /// </summary>
    public required string Description { get; init; }

    /// <summary>
    /// JSON schema for input parameters.
    /// </summary>
    public required string InputSchema { get; init; }

    /// <summary>
    /// JSON schema for output.
    /// </summary>
    public required string OutputSchema { get; init; }

    /// <summary>
    /// Risk level of this action.
    /// </summary>
    public RiskLevel Risk { get; init; } = RiskLevel.Low;

    /// <summary>
    /// Whether this action is idempotent.
    /// </summary>
    public bool Idempotent { get; init; }

    /// <summary>
    /// Default timeout in milliseconds.
    /// </summary>
    public int TimeoutMs { get; init; } = 30000;

    /// <summary>
    /// Retry policy for this action.
    /// </summary>
    public RetryPolicy? RetryPolicy { get; init; }

    /// <summary>
    /// Name of the rollback action, if applicable.
    /// </summary>
    public string? RollbackAction { get; init; }

    /// <summary>
    /// Examples of how to use this action.
    /// </summary>
    public IReadOnlyList<ActionExample>? Examples { get; init; }
}

/// <summary>
/// Example usage of an action.
/// </summary>
public sealed record ActionExample
{
    public required string Description { get; init; }
    public required IReadOnlyDictionary<string, object> Input { get; init; }
    public IReadOnlyDictionary<string, object>? ExpectedOutput { get; init; }
}

/// <summary>
/// Definition of a trigger a plugin can fire.
/// </summary>
public sealed record TriggerDefinition
{
    public required string Name { get; init; }
    public required string Description { get; init; }
    public required string EventSchema { get; init; }
    public TriggerType Type { get; init; }
    public IReadOnlyDictionary<string, object>? DefaultConfig { get; init; }
}

/// <summary>
/// Types of triggers.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TriggerType
{
    Webhook,     // External HTTP webhook
    Polling,     // Periodic polling
    FileWatch,   // File system watcher
    Schedule,    // Cron-based schedule
    Event        // System event
}

/// <summary>
/// Health check configuration.
/// </summary>
public sealed record HealthCheckConfig
{
    public string? Endpoint { get; init; }
    public int IntervalMs { get; init; } = 30000;
    public int TimeoutMs { get; init; } = 5000;
    public int FailureThreshold { get; init; } = 3;
}

/// <summary>
/// Input for an action execution.
/// </summary>
public sealed record ActionInput
{
    public required string ActionName { get; init; }
    public required IReadOnlyDictionary<string, object> Parameters { get; init; }
    public required Guid IdempotencyKey { get; init; }
    public JobId? JobId { get; init; }
    public StepId? StepId { get; init; }
    public string? TraceId { get; init; }
    public TimeSpan? Timeout { get; init; }
    public IReadOnlyDictionary<string, string>? Context { get; init; }
}

/// <summary>
/// Output from an action execution.
/// </summary>
public sealed record ActionOutput
{
    public required IReadOnlyDictionary<string, object> Data { get; init; }
    public IReadOnlyList<string>? Warnings { get; init; }
    public IReadOnlyDictionary<string, object>? Metadata { get; init; }
}

/// <summary>
/// Plugin status information.
/// </summary>
public sealed record PluginStatus
{
    public required string PluginId { get; init; }
    public PluginState State { get; init; }
    public DateTimeOffset? LastHealthCheck { get; init; }
    public bool IsHealthy { get; init; }
    public string? LastError { get; init; }
    public int ConsecutiveFailures { get; init; }
    public IReadOnlyDictionary<string, object>? Metrics { get; init; }
}

/// <summary>
/// Plugin lifecycle states.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PluginState
{
    Unloaded,
    Loading,
    Ready,
    Degraded,
    Failed,
    Disabled
}
