using LaboMax.SDK;
using LaboMax.Shared;
using LaboMax.Shared.Models;
using Microsoft.Extensions.Logging;
using System.Reflection;
using System.Runtime.Loader;

namespace LaboMax.Plugins.Host.Services;

/// <summary>
/// Loads plugins into an isolated AssemblyLoadContext.
/// </summary>
/// <remarks>
/// Architecture: Provides assembly isolation for plugins.
/// Thread Safety: Thread-safe for loading.
/// </remarks>
public sealed class PluginLoader : IDisposable
{
    private readonly ILogger<PluginLoader> _logger;
    private readonly PluginHostOptions _options;
    private PluginLoadContext? _loadContext;
    private ILaboMaxPlugin? _plugin;
    private bool _disposed;

    public ILaboMaxPlugin? Plugin => _plugin;
    public bool IsLoaded => _plugin is not null;

    public PluginLoader(ILogger<PluginLoader> logger, PluginHostOptions options)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    /// <summary>
    /// Loads the plugin from the configured path.
    /// </summary>
    public Result<ILaboMaxPlugin> Load()
    {
        if (_plugin is not null)
        {
            return Result.Success(_plugin);
        }

        try
        {
            if (!File.Exists(_options.PluginPath))
            {
                return Error.NotFound($"Plugin assembly not found: {_options.PluginPath}");
            }

            _logger.LogInformation("Loading plugin from {Path}", _options.PluginPath);

            // Create isolated load context
            var pluginDir = Path.GetDirectoryName(_options.PluginPath)!;
            _loadContext = new PluginLoadContext(_options.PluginPath, pluginDir);

            // Load the assembly
            var assembly = _loadContext.LoadFromAssemblyPath(_options.PluginPath);

            // Find the plugin type
            var pluginType = FindPluginType(assembly);
            if (pluginType is null)
            {
                return Error.PluginError(_options.PluginId, "No ILaboMaxPlugin implementation found");
            }

            // Create instance
            var instance = Activator.CreateInstance(pluginType);
            if (instance is not ILaboMaxPlugin plugin)
            {
                return Error.PluginError(_options.PluginId, "Failed to create plugin instance");
            }

            _plugin = plugin;
            _logger.LogInformation(
                "Loaded plugin {PluginId} v{Version}",
                plugin.Manifest.Id,
                plugin.Manifest.Version);

            return Result.Success(plugin);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load plugin from {Path}", _options.PluginPath);
            return Error.PluginError(_options.PluginId, $"Load failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Unloads the plugin and its assembly context.
    /// </summary>
    public void Unload()
    {
        if (_plugin is null)
        {
            return;
        }

        try
        {
            _logger.LogInformation("Unloading plugin {PluginId}", _options.PluginId);

            // Shutdown the plugin
            try
            {
                _plugin.ShutdownAsync().GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Error during plugin shutdown");
            }

            _plugin = null;

            // Unload the assembly context
            _loadContext?.Unload();
            _loadContext = null;

            // Force GC to clean up
            for (var i = 0; i < 3; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }

            _logger.LogInformation("Plugin unloaded successfully");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error unloading plugin");
        }
    }

    private static Type? FindPluginType(Assembly assembly)
    {
        foreach (var type in assembly.GetExportedTypes())
        {
            if (typeof(ILaboMaxPlugin).IsAssignableFrom(type) &&
                !type.IsAbstract &&
                !type.IsInterface)
            {
                return type;
            }
        }

        return null;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        Unload();
        _disposed = true;
    }
}

/// <summary>
/// Isolated assembly load context for plugins.
/// </summary>
internal sealed class PluginLoadContext : AssemblyLoadContext
{
    private readonly AssemblyDependencyResolver _resolver;
    private readonly string _pluginDirectory;

    public PluginLoadContext(string pluginPath, string pluginDirectory)
        : base(isCollectible: true)
    {
        _resolver = new AssemblyDependencyResolver(pluginPath);
        _pluginDirectory = pluginDirectory;
    }

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        // Try to resolve from plugin directory first
        var assemblyPath = _resolver.ResolveAssemblyToPath(assemblyName);
        if (assemblyPath is not null)
        {
            return LoadFromAssemblyPath(assemblyPath);
        }

        // Check plugin directory for the assembly
        var localPath = Path.Combine(_pluginDirectory, $"{assemblyName.Name}.dll");
        if (File.Exists(localPath))
        {
            return LoadFromAssemblyPath(localPath);
        }

        // Fall back to default context for shared assemblies
        return null;
    }

    protected override IntPtr LoadUnmanagedDll(string unmanagedDllName)
    {
        var libraryPath = _resolver.ResolveUnmanagedDllToPath(unmanagedDllName);
        if (libraryPath is not null)
        {
            return LoadUnmanagedDllFromPath(libraryPath);
        }

        return IntPtr.Zero;
    }
}
