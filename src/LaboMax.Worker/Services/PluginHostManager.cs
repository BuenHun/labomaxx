using LaboMax.Shared;
using LaboMax.Shared.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;

namespace LaboMax.Worker.Services;

/// <summary>
/// Manages out-of-process plugin hosts.
/// </summary>
/// <remarks>
/// Architecture: Spawns and manages plugin host processes.
/// Thread Safety: Thread-safe.
/// </remarks>
public sealed class PluginHostManager : IDisposable
{
    private readonly ILogger<PluginHostManager> _logger;
    private readonly WorkerOptions _options;
    private readonly ConcurrentDictionary<string, PluginHostProcess> _hosts = new();
    private readonly SemaphoreSlim _lock = new(1, 1);
    private bool _disposed;

    public PluginHostManager(
        ILogger<PluginHostManager> logger,
        IOptions<WorkerOptions> options)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
    }

    /// <summary>
    /// Ensures a plugin is loaded, spawning the host if needed.
    /// </summary>
    public async Task<Result<Unit>> EnsurePluginLoadedAsync(
        string pluginId,
        string pluginPath,
        CancellationToken ct = default)
    {
        if (_hosts.TryGetValue(pluginId, out var existing) && existing.IsRunning)
        {
            return Result.Success();
        }

        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            // Double-check after acquiring lock
            if (_hosts.TryGetValue(pluginId, out existing) && existing.IsRunning)
            {
                return Result.Success();
            }

            // Clean up any dead host
            if (existing is not null)
            {
                existing.Dispose();
                _hosts.TryRemove(pluginId, out _);
            }

            // Spawn new host
            var host = await SpawnHostAsync(pluginId, pluginPath, ct).ConfigureAwait(false);
            _hosts[pluginId] = host;

            _logger.LogInformation("Plugin host spawned for {PluginId}", pluginId);
            return Result.Success();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to spawn plugin host for {PluginId}", pluginId);
            return Error.PluginError(pluginId, $"Failed to spawn host: {ex.Message}");
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>
    /// Executes an action on a plugin.
    /// </summary>
    public async Task<Result<ActionOutput>> ExecuteAsync(
        string pluginId,
        ActionInput input,
        CancellationToken ct = default)
    {
        if (!_hosts.TryGetValue(pluginId, out var host) || !host.IsRunning)
        {
            return Error.PluginError(pluginId, "Plugin host not running");
        }

        return await host.ExecuteAsync(input, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Unloads a plugin and terminates its host.
    /// </summary>
    public async Task<Result<Unit>> UnloadPluginAsync(string pluginId, CancellationToken ct = default)
    {
        if (_hosts.TryRemove(pluginId, out var host))
        {
            await host.ShutdownAsync(ct).ConfigureAwait(false);
            host.Dispose();
            _logger.LogInformation("Plugin {PluginId} unloaded", pluginId);
        }

        return Result.Success();
    }

    private async Task<PluginHostProcess> SpawnHostAsync(
        string pluginId,
        string pluginPath,
        CancellationToken ct)
    {
        var pipeName = $"labomax-plugin-{pluginId}-{Guid.NewGuid():N}";
        var hostExePath = Path.Combine(
            AppContext.BaseDirectory,
            "LaboMax.Plugins.Host.exe");

        if (!File.Exists(hostExePath))
        {
            // Try to find it in development
            hostExePath = Path.Combine(
                Path.GetDirectoryName(typeof(PluginHostManager).Assembly.Location)!,
                "..",
                "..",
                "..",
                "..",
                "LaboMax.Plugins.Host",
                "bin",
                "Debug",
                "net8.0-windows",
                "LaboMax.Plugins.Host.exe");
        }

        var processInfo = new ProcessStartInfo
        {
            FileName = hostExePath,
            Arguments = $"--plugin-path \"{pluginPath}\" " +
                       $"--plugin-id \"{pluginId}\" " +
                       $"--parent-pid {Environment.ProcessId} " +
                       $"--pipe-name \"{pipeName}\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        var process = Process.Start(processInfo);
        if (process is null)
        {
            throw new InvalidOperationException("Failed to start plugin host process");
        }

        _logger.LogDebug(
            "Spawned plugin host process {PID} for {PluginId}",
            process.Id,
            pluginId);

        // Wait for host to be ready
        await Task.Delay(500, ct).ConfigureAwait(false);

        return new PluginHostProcess(pluginId, process, pipeName, _logger);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        foreach (var host in _hosts.Values)
        {
            host.Dispose();
        }

        _hosts.Clear();
        _lock.Dispose();
        _disposed = true;
    }
}

/// <summary>
/// Represents a running plugin host process.
/// </summary>
internal sealed class PluginHostProcess : IDisposable
{
    private readonly string _pluginId;
    private readonly Process _process;
    private readonly string _pipeName;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _pipeLock = new(1, 1);
    private bool _disposed;

    public bool IsRunning => !_process.HasExited;

    public PluginHostProcess(
        string pluginId,
        Process process,
        string pipeName,
        ILogger logger)
    {
        _pluginId = pluginId;
        _process = process;
        _pipeName = pipeName;
        _logger = logger;
    }

    public async Task<Result<ActionOutput>> ExecuteAsync(
        ActionInput input,
        CancellationToken ct = default)
    {
        await _pipeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            using var pipeClient = new NamedPipeClientStream(
                ".",
                _pipeName,
                PipeDirection.InOut,
                PipeOptions.Asynchronous);

            await pipeClient.ConnectAsync(5000, ct).ConfigureAwait(false);

            using var reader = new StreamReader(pipeClient, Encoding.UTF8, leaveOpen: true);
            await using var writer = new StreamWriter(pipeClient, Encoding.UTF8, leaveOpen: true);
            writer.AutoFlush = true;

            var command = new
            {
                Type = "execute",
                Payload = input
            };

            var commandJson = JsonSerializer.Serialize(command);
            await writer.WriteLineAsync(commandJson).ConfigureAwait(false);

            var responseJson = await reader.ReadLineAsync(ct).ConfigureAwait(false);
            if (string.IsNullOrEmpty(responseJson))
            {
                return Error.PluginError(_pluginId, "No response from plugin host");
            }

            var response = JsonSerializer.Deserialize<PluginResponse>(responseJson);
            if (response is null)
            {
                return Error.PluginError(_pluginId, "Invalid response from plugin host");
            }

            if (!response.Success)
            {
                return Error.PluginError(_pluginId, response.Error ?? "Unknown error", response.ErrorCode);
            }

            if (response.Payload is null)
            {
                return new ActionOutput { Data = new Dictionary<string, object>() };
            }

            var output = JsonSerializer.Deserialize<ActionOutput>(response.Payload.Value.GetRawText());
            return output ?? new ActionOutput { Data = new Dictionary<string, object>() };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to execute action on plugin {PluginId}", _pluginId);
            return Error.PluginError(_pluginId, $"Execution failed: {ex.Message}");
        }
        finally
        {
            _pipeLock.Release();
        }
    }

    public async Task ShutdownAsync(CancellationToken ct = default)
    {
        try
        {
            using var pipeClient = new NamedPipeClientStream(
                ".",
                _pipeName,
                PipeDirection.InOut,
                PipeOptions.Asynchronous);

            await pipeClient.ConnectAsync(1000, ct).ConfigureAwait(false);

            await using var writer = new StreamWriter(pipeClient, Encoding.UTF8, leaveOpen: true);
            writer.AutoFlush = true;

            var command = JsonSerializer.Serialize(new { Type = "shutdown" });
            await writer.WriteLineAsync(command).ConfigureAwait(false);

            // Wait for process to exit
            await Task.Delay(1000, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Error during plugin shutdown, killing process");
        }

        if (!_process.HasExited)
        {
            _process.Kill(entireProcessTree: true);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        if (!_process.HasExited)
        {
            try
            {
                _process.Kill(entireProcessTree: true);
            }
            catch
            {
                // Ignore errors during cleanup
            }
        }

        _process.Dispose();
        _pipeLock.Dispose();
        _disposed = true;
    }

    private sealed class PluginResponse
    {
        public bool Success { get; set; }
        public string? Error { get; set; }
        public string? ErrorCode { get; set; }
        public JsonElement? Payload { get; set; }
    }
}
