using LaboMax.SDK;
using LaboMax.Shared;
using LaboMax.Shared.Models;
using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;

namespace LaboMax.Core.Workflow;

/// <summary>
/// Default implementation of IPluginManager.
/// Manages plugin lifecycle and provides access to loaded plugins.
/// </summary>
public sealed class PluginManager : IPluginManager
{
    private readonly ILogger<PluginManager> _logger;
    private readonly ConcurrentDictionary<string, ILaboMaxPlugin> _plugins = new();

    public PluginManager(ILogger<PluginManager> logger)
    {
        _logger = logger;
    }

    /// <inheritdoc/>
    public Task<Result<ILaboMaxPlugin>> GetPluginAsync(string pluginId, CancellationToken ct = default)
    {
        if (_plugins.TryGetValue(pluginId, out var plugin))
        {
            return Task.FromResult(Result<ILaboMaxPlugin>.Success(plugin));
        }

        _logger.LogWarning("Plugin {PluginId} not found", pluginId);
        return Task.FromResult(Result<ILaboMaxPlugin>.Failure(
            Error.NotFound("PLUGIN_NOT_FOUND", $"Plugin '{pluginId}' is not loaded")));
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<PluginStatus>> ListPluginsAsync(CancellationToken ct = default)
    {
        var statuses = _plugins.Values.Select(p => new PluginStatus
        {
            PluginId = p.Manifest.Id,
            State = PluginState.Ready,
            LastHealthCheck = DateTimeOffset.UtcNow,
            IsHealthy = true
        }).ToList();

        return Task.FromResult<IReadOnlyList<PluginStatus>>(statuses);
    }

    /// <summary>
    /// Registers a plugin with the manager.
    /// </summary>
    public void RegisterPlugin(ILaboMaxPlugin plugin)
    {
        if (_plugins.TryAdd(plugin.Manifest.Id, plugin))
        {
            _logger.LogInformation("Plugin registered: {PluginId} v{Version}",
                plugin.Manifest.Id, plugin.Manifest.Version);
        }
    }

    /// <summary>
    /// Unregisters a plugin from the manager.
    /// </summary>
    public void UnregisterPlugin(string pluginId)
    {
        if (_plugins.TryRemove(pluginId, out var plugin))
        {
            _logger.LogInformation("Plugin unregistered: {PluginId}", pluginId);
        }
    }
}
