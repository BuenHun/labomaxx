using LaboMax.Shared;
using LaboMax.Shared.Models;

namespace LaboMax.SDK;

/// <summary>
/// Base interface for all LaboMax plugins.
/// </summary>
/// <remarks>
/// Architecture: Plugin contract following the Dependency Inversion Principle.
/// Thread Safety: Implementations must be thread-safe.
/// </remarks>
public interface ILaboMaxPlugin
{
    /// <summary>
    /// Gets the plugin manifest describing capabilities and requirements.
    /// </summary>
    PluginManifest Manifest { get; }

    /// <summary>
    /// Initializes the plugin with the provided context.
    /// </summary>
    /// <param name="context">Plugin initialization context.</param>
    /// <param name="ct">Cancellation token.</param>
    Task InitializeAsync(IPluginContext context, CancellationToken ct = default);

    /// <summary>
    /// Shuts down the plugin gracefully.
    /// </summary>
    /// <param name="ct">Cancellation token.</param>
    Task ShutdownAsync(CancellationToken ct = default);

    /// <summary>
    /// Performs a health check on the plugin.
    /// </summary>
    Task<ComponentHealth> HealthCheckAsync(CancellationToken ct = default);
}

/// <summary>
/// Interface for plugins that can execute actions.
/// </summary>
public interface IActionPlugin : ILaboMaxPlugin
{
    /// <summary>
    /// Executes an action with the given input.
    /// </summary>
    Task<Result<ActionOutput>> ExecuteAsync(ActionInput input, CancellationToken ct = default);

    /// <summary>
    /// Validates action input without executing.
    /// </summary>
    Task<Result<Unit>> ValidateInputAsync(ActionInput input, CancellationToken ct = default);
}

/// <summary>
/// Interface for plugins that can trigger workflows.
/// </summary>
public interface ITriggerPlugin : ILaboMaxPlugin
{
    /// <summary>
    /// Event raised when a trigger fires.
    /// </summary>
    event EventHandler<TriggerEventArgs>? TriggerFired;

    /// <summary>
    /// Starts listening for trigger events.
    /// </summary>
    Task StartListeningAsync(CancellationToken ct = default);

    /// <summary>
    /// Stops listening for trigger events.
    /// </summary>
    Task StopListeningAsync(CancellationToken ct = default);

    /// <summary>
    /// Gets the current listening state.
    /// </summary>
    bool IsListening { get; }
}

/// <summary>
/// Interface for plugins that connect to external services.
/// </summary>
public interface IConnectorPlugin : IActionPlugin
{
    /// <summary>
    /// Tests the connection to the external service.
    /// </summary>
    Task<Result<ConnectionTestResult>> TestConnectionAsync(CancellationToken ct = default);

    /// <summary>
    /// Gets available actions for this connector.
    /// </summary>
    IReadOnlyList<ActionDefinition> GetAvailableActions();

    /// <summary>
    /// Refreshes credentials or tokens if needed.
    /// </summary>
    Task<Result<Unit>> RefreshCredentialsAsync(CancellationToken ct = default);
}

/// <summary>
/// Context provided to plugins during initialization.
/// </summary>
public interface IPluginContext
{
    /// <summary>
    /// Plugin-specific logger.
    /// </summary>
    Microsoft.Extensions.Logging.ILogger Logger { get; }

    /// <summary>
    /// Access to secrets (plugin-scoped).
    /// </summary>
    IPluginSecrets Secrets { get; }

    /// <summary>
    /// Plugin configuration.
    /// </summary>
    IPluginConfiguration Configuration { get; }

    /// <summary>
    /// HTTP client factory for external requests.
    /// </summary>
    IPluginHttpClientFactory HttpClientFactory { get; }

    /// <summary>
    /// Path to plugin's data directory.
    /// </summary>
    string DataDirectory { get; }

    /// <summary>
    /// Plugin's unique identifier.
    /// </summary>
    string PluginId { get; }

    /// <summary>
    /// Requests a capability from the host.
    /// </summary>
    Task<Result<T>> RequestCapabilityAsync<T>(string capabilityName, CancellationToken ct = default)
        where T : class;
}

/// <summary>
/// Plugin-scoped secrets access.
/// </summary>
public interface IPluginSecrets
{
    /// <summary>
    /// Gets a secret value.
    /// </summary>
    Task<Result<string>> GetAsync(string key, CancellationToken ct = default);

    /// <summary>
    /// Sets a secret value.
    /// </summary>
    Task<Result<Unit>> SetAsync(string key, string value, CancellationToken ct = default);

    /// <summary>
    /// Checks if a secret exists.
    /// </summary>
    Task<bool> ExistsAsync(string key, CancellationToken ct = default);
}

/// <summary>
/// Plugin configuration access.
/// </summary>
public interface IPluginConfiguration
{
    /// <summary>
    /// Gets a configuration value.
    /// </summary>
    T? Get<T>(string key);

    /// <summary>
    /// Gets a required configuration value.
    /// </summary>
    T GetRequired<T>(string key);

    /// <summary>
    /// Gets all configuration as a dictionary.
    /// </summary>
    IReadOnlyDictionary<string, object> GetAll();

    /// <summary>
    /// Binds configuration to a typed object.
    /// </summary>
    T Bind<T>() where T : new();
}

/// <summary>
/// Event arguments for trigger events.
/// </summary>
public sealed class TriggerEventArgs : EventArgs
{
    /// <summary>
    /// Trigger name that fired.
    /// </summary>
    public required string TriggerName { get; init; }

    /// <summary>
    /// Event payload.
    /// </summary>
    public required IReadOnlyDictionary<string, object> Payload { get; init; }

    /// <summary>
    /// When the trigger fired.
    /// </summary>
    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>
    /// Correlation ID for tracking.
    /// </summary>
    public string? CorrelationId { get; init; }

    /// <summary>
    /// Idempotency key to prevent duplicate processing.
    /// </summary>
    public Guid IdempotencyKey { get; init; } = Guid.NewGuid();
}

/// <summary>
/// Result of a connection test.
/// </summary>
public sealed record ConnectionTestResult
{
    public required bool IsConnected { get; init; }
    public string? Message { get; init; }
    public TimeSpan Latency { get; init; }
    public IReadOnlyDictionary<string, object>? Details { get; init; }
}

/// <summary>
/// HTTP client factory interface for plugins.
/// </summary>
public interface IPluginHttpClientFactory
{
    /// <summary>
    /// Creates an HTTP client.
    /// </summary>
    HttpClient CreateClient(string? name = null);
}

/// <summary>
/// Extension methods for IPluginConfiguration.
/// </summary>
public static class PluginConfigurationExtensions
{
    /// <summary>
    /// Gets a configuration value or default.
    /// </summary>
    public static string? GetValueOrDefault(this IPluginConfiguration config, string key)
    {
        return config.Get<string>(key);
    }

    /// <summary>
    /// Gets a configuration value or default with fallback.
    /// </summary>
    public static T GetValueOrDefault<T>(this IPluginConfiguration config, string key, T defaultValue)
    {
        var value = config.Get<T>(key);
        return value ?? defaultValue;
    }
}
