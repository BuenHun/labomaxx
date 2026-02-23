using LaboMax.Shared;
using LaboMax.Shared.Models;
using Microsoft.Extensions.Logging;
using System.Reflection;

namespace LaboMax.SDK;

/// <summary>
/// Simplified plugin base class for legacy compatibility.
/// Implements ILaboMaxPlugin with automatic manifest generation from attributes.
/// </summary>
public abstract class PluginBase : ILaboMaxPlugin
{
    private PluginManifest? _manifest;

    /// <summary>
    /// Plugin context after initialization.
    /// </summary>
    protected IPluginContext? Context { get; private set; }

    /// <summary>
    /// Gets the plugin manifest, automatically generated from [Plugin] attribute.
    /// </summary>
    public PluginManifest Manifest => _manifest ??= GenerateManifest();

    /// <summary>
    /// Generates the manifest from class attributes.
    /// </summary>
    private PluginManifest GenerateManifest()
    {
        var type = GetType();
        var pluginAttr = type.GetCustomAttribute<PluginAttribute>();

        var id = pluginAttr?.Id ?? type.Name.Replace("Plugin", "").ToLowerInvariant();
        var displayName = pluginAttr?.DisplayName ?? type.Name;
        var description = pluginAttr?.Description ?? "";
        var version = pluginAttr?.Version ?? "1.0.0";
        var author = pluginAttr?.Author ?? "LaboMax";

        // Collect actions from methods with [Action] attribute
        var actions = new List<ActionDefinition>();
        foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance))
        {
            var actionAttr = method.GetCustomAttribute<ActionAttribute>();
            if (actionAttr != null)
            {
                // Build JSON schema for input parameters
                var inputSchema = BuildJsonSchema(method);

                actions.Add(new ActionDefinition
                {
                    Name = actionAttr.Name,
                    Description = actionAttr.Description,
                    Risk = actionAttr.Risk,
                    Idempotent = actionAttr.Idempotent,
                    TimeoutMs = actionAttr.TimeoutMs,
                    InputSchema = inputSchema,
                    OutputSchema = "{\"type\": \"object\"}"
                });
            }
        }

        return new PluginManifest
        {
            Id = id,
            DisplayName = displayName,
            Description = description,
            Version = version,
            Author = author,
            Actions = actions
        };
    }

    private static string BuildJsonSchema(MethodInfo method)
    {
        var properties = new List<string>();
        var required = new List<string>();

        foreach (var param in method.GetParameters())
        {
            if (param.ParameterType == typeof(CancellationToken))
                continue;

            var paramAttr = param.GetCustomAttribute<ActionParamAttribute>();
            var name = paramAttr?.Name ?? param.Name ?? "param";
            var desc = paramAttr?.Description ?? "";
            var jsonType = MapToJsonType(param.ParameterType);

            properties.Add($"\"{name}\": {{\"type\": \"{jsonType}\", \"description\": \"{desc}\"}}");

            if (paramAttr?.Required == true || (!param.HasDefaultValue && paramAttr?.Required != false))
            {
                required.Add($"\"{name}\"");
            }
        }

        return $"{{\"type\": \"object\", \"properties\": {{{string.Join(", ", properties)}}}, \"required\": [{string.Join(", ", required)}]}}";
    }

    private static string MapToJsonType(Type type)
    {
        var underlying = Nullable.GetUnderlyingType(type) ?? type;
        if (underlying == typeof(string)) return "string";
        if (underlying == typeof(int) || underlying == typeof(long)) return "integer";
        if (underlying == typeof(double) || underlying == typeof(float)) return "number";
        if (underlying == typeof(bool)) return "boolean";
        if (underlying.IsArray || (underlying.IsGenericType && underlying.GetGenericTypeDefinition() == typeof(List<>)))
            return "array";
        return "object";
    }

    /// <summary>
    /// Initializes the plugin with configuration.
    /// </summary>
    public virtual Task<Result<Unit>> InitializeAsync(
        IReadOnlyDictionary<string, string> config,
        CancellationToken ct = default)
        => Task.FromResult(Result.Success());

    /// <summary>
    /// Initializes the plugin with full context (ILaboMaxPlugin implementation).
    /// </summary>
    Task ILaboMaxPlugin.InitializeAsync(IPluginContext context, CancellationToken ct)
    {
        Context = context;
        return InitializeAsync(context, ct).ContinueWith(t => { }, ct);
    }

    /// <summary>
    /// Initializes the plugin with full context.
    /// </summary>
    public virtual Task<Result<Unit>> InitializeAsync(
        IPluginContext context,
        CancellationToken ct = default)
    {
        Context = context;
        return Task.FromResult(Result.Success());
    }

    /// <summary>
    /// Shuts down the plugin (ILaboMaxPlugin implementation).
    /// </summary>
    Task ILaboMaxPlugin.ShutdownAsync(CancellationToken ct)
    {
        return ShutdownAsync(ct).ContinueWith(t => { }, ct);
    }

    /// <summary>
    /// Shuts down the plugin.
    /// </summary>
    public virtual Task<Result<Unit>> ShutdownAsync(CancellationToken ct = default)
        => Task.FromResult(Result.Success());

    /// <summary>
    /// Performs a health check.
    /// </summary>
    public virtual Task<ComponentHealth> HealthCheckAsync(CancellationToken ct = default)
        => Task.FromResult(new ComponentHealth
        {
            Status = HealthState.Healthy,
            Description = "Plugin is running"
        });
}

/// <summary>
/// Base class for action plugins providing common functionality.
/// </summary>
/// <remarks>
/// Architecture: Template Method pattern for plugin implementation.
/// Thread Safety: Thread-safe for concurrent action execution.
/// </remarks>
public abstract class ActionPluginBase : IActionPlugin
{
    private IPluginContext? _context;
    private bool _isInitialized;
    private readonly SemaphoreSlim _initLock = new(1, 1);

    /// <summary>
    /// Gets the plugin manifest.
    /// </summary>
    public abstract PluginManifest Manifest { get; }

    /// <summary>
    /// Gets the plugin context after initialization.
    /// </summary>
    protected IPluginContext Context => _context
        ?? throw new InvalidOperationException("Plugin not initialized");

    /// <summary>
    /// Gets the logger.
    /// </summary>
    protected ILogger Logger => Context.Logger;

    /// <inheritdoc />
    public async Task InitializeAsync(IPluginContext context, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        await _initLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_isInitialized)
            {
                return;
            }

            _context = context;
            await OnInitializeAsync(ct).ConfigureAwait(false);
            _isInitialized = true;

            Logger.LogInformation(
                "Plugin {PluginId} v{Version} initialized",
                Manifest.Id,
                Manifest.Version);
        }
        finally
        {
            _initLock.Release();
        }
    }

    /// <inheritdoc />
    public async Task ShutdownAsync(CancellationToken ct = default)
    {
        await _initLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!_isInitialized)
            {
                return;
            }

            await OnShutdownAsync(ct).ConfigureAwait(false);
            _isInitialized = false;

            Logger.LogInformation("Plugin {PluginId} shut down", Manifest.Id);
        }
        finally
        {
            _initLock.Release();
        }
    }

    /// <inheritdoc />
    public virtual Task<ComponentHealth> HealthCheckAsync(CancellationToken ct = default)
    {
        return Task.FromResult(new ComponentHealth
        {
            Status = _isInitialized ? HealthState.Healthy : HealthState.Unhealthy,
            Description = _isInitialized ? "Plugin is running" : "Plugin not initialized"
        });
    }

    /// <inheritdoc />
    public async Task<Result<ActionOutput>> ExecuteAsync(ActionInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (!_isInitialized)
        {
            return Error.PluginError(Manifest.Id, "Plugin not initialized");
        }

        // Validate input first
        var validationResult = await ValidateInputAsync(input, ct).ConfigureAwait(false);
        if (validationResult.IsFailure)
        {
            return Result<ActionOutput>.Failure(validationResult.Error);
        }

        // Find the action handler
        var handler = GetActionHandler(input.ActionName);
        if (handler is null)
        {
            return Error.NotFound(
                $"Action '{input.ActionName}' not found in plugin '{Manifest.Id}'",
                "Action",
                input.ActionName);
        }

        using var activity = Telemetry.StartPluginActivity(Manifest.Id, input.ActionName);

        try
        {
            Logger.LogDebug(
                "Executing action {Action} with idempotency key {IdempotencyKey}",
                input.ActionName,
                input.IdempotencyKey);

            var result = await handler(input, ct).ConfigureAwait(false);

            if (result.IsSuccess)
            {
                Telemetry.PluginActions.Add(1,
                    new KeyValuePair<string, object?>("plugin.id", Manifest.Id),
                    new KeyValuePair<string, object?>("action.name", input.ActionName),
                    new KeyValuePair<string, object?>("status", "success"));
            }
            else
            {
                Telemetry.RecordError(activity, result.Error);
                Telemetry.PluginErrors.Add(1,
                    new KeyValuePair<string, object?>("plugin.id", Manifest.Id),
                    new KeyValuePair<string, object?>("action.name", input.ActionName),
                    new KeyValuePair<string, object?>("error.code", result.Error.Code));
            }

            return result;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            Logger.LogWarning("Action {Action} cancelled", input.ActionName);
            throw;
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Action {Action} failed with exception", input.ActionName);
            Telemetry.RecordException(activity, ex);
            Telemetry.PluginErrors.Add(1,
                new KeyValuePair<string, object?>("plugin.id", Manifest.Id),
                new KeyValuePair<string, object?>("action.name", input.ActionName),
                new KeyValuePair<string, object?>("error.type", ex.GetType().Name));

            return Error.PluginError(Manifest.Id, ex.Message, input.ActionName);
        }
    }

    /// <inheritdoc />
    public virtual Task<Result<Unit>> ValidateInputAsync(ActionInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        var action = Manifest.Actions.FirstOrDefault(a => a.Name == input.ActionName);
        if (action is null)
        {
            return Task.FromResult<Result<Unit>>(
                Error.NotFound($"Action '{input.ActionName}' not found", "Action", input.ActionName));
        }

        // Subclasses can override for custom validation
        return Task.FromResult(Result.Success());
    }

    /// <summary>
    /// Called during initialization. Override to perform setup.
    /// </summary>
    protected virtual Task OnInitializeAsync(CancellationToken ct) => Task.CompletedTask;

    /// <summary>
    /// Called during shutdown. Override to perform cleanup.
    /// </summary>
    protected virtual Task OnShutdownAsync(CancellationToken ct) => Task.CompletedTask;

    /// <summary>
    /// Gets the handler for a specific action. Must be implemented by subclasses.
    /// </summary>
    protected abstract Func<ActionInput, CancellationToken, Task<Result<ActionOutput>>>?
        GetActionHandler(string actionName);
}

/// <summary>
/// Base class for connector plugins.
/// </summary>
public abstract class ConnectorPluginBase : ActionPluginBase, IConnectorPlugin
{
    /// <inheritdoc />
    public abstract Task<Result<ConnectionTestResult>> TestConnectionAsync(CancellationToken ct = default);

    /// <inheritdoc />
    public IReadOnlyList<ActionDefinition> GetAvailableActions() => Manifest.Actions;

    /// <inheritdoc />
    public virtual Task<Result<Unit>> RefreshCredentialsAsync(CancellationToken ct = default)
    {
        // Default: no credential refresh needed
        return Task.FromResult(Result.Success());
    }

    /// <inheritdoc />
    public override async Task<ComponentHealth> HealthCheckAsync(CancellationToken ct = default)
    {
        var baseHealth = await base.HealthCheckAsync(ct).ConfigureAwait(false);
        if (baseHealth.Status != HealthState.Healthy)
        {
            return baseHealth;
        }

        var connectionResult = await TestConnectionAsync(ct).ConfigureAwait(false);

        return new ComponentHealth
        {
            Status = connectionResult.IsSuccess && connectionResult.Value.IsConnected
                ? HealthState.Healthy
                : HealthState.Degraded,
            Description = connectionResult.Match(
                r => r.Message ?? "Connected",
                e => e.Message),
            ResponseTime = connectionResult.IsSuccess
                ? connectionResult.Value.Latency
                : null
        };
    }
}

/// <summary>
/// Base class for trigger plugins.
/// </summary>
public abstract class TriggerPluginBase : ActionPluginBase, ITriggerPlugin
{
    private volatile bool _isListening;

    /// <inheritdoc />
    public event EventHandler<TriggerEventArgs>? TriggerFired;

    /// <inheritdoc />
    public bool IsListening => _isListening;

    /// <inheritdoc />
    public async Task StartListeningAsync(CancellationToken ct = default)
    {
        if (_isListening)
        {
            return;
        }

        await OnStartListeningAsync(ct).ConfigureAwait(false);
        _isListening = true;

        Logger.LogInformation("Trigger plugin {PluginId} started listening", Manifest.Id);
    }

    /// <inheritdoc />
    public async Task StopListeningAsync(CancellationToken ct = default)
    {
        if (!_isListening)
        {
            return;
        }

        await OnStopListeningAsync(ct).ConfigureAwait(false);
        _isListening = false;

        Logger.LogInformation("Trigger plugin {PluginId} stopped listening", Manifest.Id);
    }

    /// <summary>
    /// Raises the TriggerFired event.
    /// </summary>
    protected void RaiseTrigger(string triggerName, IReadOnlyDictionary<string, object> payload)
    {
        var args = new TriggerEventArgs
        {
            TriggerName = triggerName,
            Payload = payload
        };

        Logger.LogDebug(
            "Trigger {TriggerName} fired with idempotency key {IdempotencyKey}",
            triggerName,
            args.IdempotencyKey);

        TriggerFired?.Invoke(this, args);
    }

    /// <summary>
    /// Called when starting to listen. Override to set up listeners.
    /// </summary>
    protected abstract Task OnStartListeningAsync(CancellationToken ct);

    /// <summary>
    /// Called when stopping listening. Override to tear down listeners.
    /// </summary>
    protected abstract Task OnStopListeningAsync(CancellationToken ct);
}
