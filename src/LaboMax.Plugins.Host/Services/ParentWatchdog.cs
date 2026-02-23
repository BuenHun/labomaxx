using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System.Diagnostics;

namespace LaboMax.Plugins.Host.Services;

/// <summary>
/// Monitors parent process and exits if parent dies.
/// </summary>
/// <remarks>
/// Architecture: Ensures orphaned plugin hosts terminate.
/// Thread Safety: Thread-safe.
/// </remarks>
public sealed class ParentWatchdog : BackgroundService
{
    private readonly ILogger<ParentWatchdog> _logger;
    private readonly PluginHostOptions _options;
    private readonly IHostApplicationLifetime _lifetime;

    public ParentWatchdog(
        ILogger<ParentWatchdog> logger,
        PluginHostOptions options,
        IHostApplicationLifetime lifetime)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _lifetime = lifetime ?? throw new ArgumentNullException(nameof(lifetime));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Parent watchdog started, monitoring PID {ParentPid}", _options.ParentProcessId);

        Process? parentProcess = null;

        try
        {
            parentProcess = Process.GetProcessById(_options.ParentProcessId);
            _logger.LogDebug("Parent process: {Name} (PID {Pid})", parentProcess.ProcessName, parentProcess.Id);
        }
        catch (ArgumentException)
        {
            _logger.LogError("Parent process {ParentPid} not found, shutting down", _options.ParentProcessId);
            _lifetime.StopApplication();
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken).ConfigureAwait(false);

                if (parentProcess.HasExited)
                {
                    _logger.LogWarning("Parent process has exited, shutting down plugin host");
                    _lifetime.StopApplication();
                    return;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error checking parent process");
            }
        }

        _logger.LogInformation("Parent watchdog stopped");
    }
}
