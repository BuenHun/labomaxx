using LaboMax.SDK;
using LaboMax.Shared;
using LaboMax.Shared.Models;
using Microsoft.Extensions.Logging;
using System.Text.Json;

namespace LaboMax.Plugins.Host.Services;

/// <summary>
/// Executes plugin actions with timeout and error handling.
/// </summary>
/// <remarks>
/// Architecture: Executes actions in isolation with resource limits.
/// Thread Safety: Thread-safe.
/// </remarks>
public sealed class PluginExecutor
{
    private readonly ILogger<PluginExecutor> _logger;
    private readonly PluginLoader _loader;
    private readonly SemaphoreSlim _executionLock = new(1, 1);

    public PluginExecutor(ILogger<PluginExecutor> logger, PluginLoader loader)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _loader = loader ?? throw new ArgumentNullException(nameof(loader));
    }

    /// <summary>
    /// Executes an action on the loaded plugin.
    /// </summary>
    public async Task<Result<ActionOutput>> ExecuteAsync(
        ActionInput input,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (!_loader.IsLoaded)
        {
            return Error.PluginError(input.ActionName, "Plugin not loaded");
        }

        var plugin = _loader.Plugin!;

        if (plugin is not IActionPlugin actionPlugin)
        {
            return Error.PluginError(input.ActionName, "Plugin does not support actions");
        }

        await _executionLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var timeout = input.Timeout ?? TimeSpan.FromSeconds(30);
            _logger.LogDebug(
                "Executing action {Action} with timeout {Timeout}",
                input.ActionName,
                timeout);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(timeout);

            var result = await actionPlugin.ExecuteAsync(input, timeoutCts.Token)
                .ConfigureAwait(false);

            if (result.IsSuccess)
            {
                _logger.LogDebug("Action {Action} completed successfully", input.ActionName);
            }
            else
            {
                _logger.LogWarning(
                    "Action {Action} failed: {Error}",
                    input.ActionName,
                    result.Error.Message);
            }

            return result;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            var timeoutMs = input.Timeout.HasValue ? (int)input.Timeout.Value.TotalMilliseconds : 30000;
            _logger.LogWarning("Action {Action} timed out", input.ActionName);
            return Error.Timeout($"Action {input.ActionName} timed out", timeoutMs);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Action {Action} threw exception", input.ActionName);
            return Error.PluginError(input.ActionName, ex.Message, input.ActionName);
        }
        finally
        {
            _executionLock.Release();
        }
    }

    /// <summary>
    /// Gets the plugin manifest.
    /// </summary>
    public Result<PluginManifest> GetManifest()
    {
        if (!_loader.IsLoaded)
        {
            return Error.PluginError("unknown", "Plugin not loaded");
        }

        return _loader.Plugin!.Manifest;
    }

    /// <summary>
    /// Performs a health check on the plugin.
    /// </summary>
    public async Task<Result<ComponentHealth>> HealthCheckAsync(CancellationToken ct = default)
    {
        if (!_loader.IsLoaded)
        {
            return new ComponentHealth
            {
                Status = HealthState.Unhealthy,
                Description = "Plugin not loaded",
                LastChecked = DateTimeOffset.UtcNow
            };
        }

        try
        {
            var health = await _loader.Plugin!.HealthCheckAsync(ct).ConfigureAwait(false);
            return health;
        }
        catch (Exception ex)
        {
            return new ComponentHealth
            {
                Status = HealthState.Unhealthy,
                Description = $"Health check failed: {ex.Message}",
                LastChecked = DateTimeOffset.UtcNow
            };
        }
    }
}
