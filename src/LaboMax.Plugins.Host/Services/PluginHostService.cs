using LaboMax.SDK;
using LaboMax.Shared;
using LaboMax.Shared.Models;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;

namespace LaboMax.Plugins.Host.Services;

/// <summary>
/// Main plugin host service that handles IPC communication.
/// </summary>
/// <remarks>
/// Architecture: Communicates with Core via named pipes.
/// Thread Safety: Thread-safe.
/// </remarks>
public sealed class PluginHostService : BackgroundService
{
    private readonly ILogger<PluginHostService> _logger;
    private readonly PluginHostOptions _options;
    private readonly PluginLoader _loader;
    private readonly PluginExecutor _executor;

    public PluginHostService(
        ILogger<PluginHostService> logger,
        PluginHostOptions options,
        PluginLoader loader,
        PluginExecutor executor)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _loader = loader ?? throw new ArgumentNullException(nameof(loader));
        _executor = executor ?? throw new ArgumentNullException(nameof(executor));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Plugin host service starting");

        // Load the plugin
        var loadResult = _loader.Load();
        if (loadResult.IsFailure)
        {
            _logger.LogError("Failed to load plugin: {Error}", loadResult.Error);
            return;
        }

        var plugin = loadResult.Value;

        // Initialize the plugin
        try
        {
            var context = new HostPluginContext(_options.PluginId, _logger);
            await plugin.InitializeAsync(context, stoppingToken).ConfigureAwait(false);
            _logger.LogInformation("Plugin initialized successfully");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to initialize plugin");
            return;
        }

        // Start listening for commands
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var pipeServer = new NamedPipeServerStream(
                    _options.PipeName,
                    PipeDirection.InOut,
                    1,
                    PipeTransmissionMode.Message,
                    PipeOptions.Asynchronous);

                _logger.LogDebug("Waiting for connection on pipe: {PipeName}", _options.PipeName);

                await pipeServer.WaitForConnectionAsync(stoppingToken).ConfigureAwait(false);
                _logger.LogDebug("Client connected");

                await HandleConnectionAsync(pipeServer, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error handling pipe connection");
                await Task.Delay(1000, stoppingToken).ConfigureAwait(false);
            }
        }

        // Shutdown
        _loader.Unload();
        _logger.LogInformation("Plugin host service stopped");
    }

    private async Task HandleConnectionAsync(
        NamedPipeServerStream pipe,
        CancellationToken ct)
    {
        using var reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);
        await using var writer = new StreamWriter(pipe, Encoding.UTF8, leaveOpen: true);
        writer.AutoFlush = true;

        while (pipe.IsConnected && !ct.IsCancellationRequested)
        {
            try
            {
                var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                if (string.IsNullOrEmpty(line))
                {
                    break;
                }

                var response = await ProcessCommandAsync(line, ct).ConfigureAwait(false);
                await writer.WriteLineAsync(response).ConfigureAwait(false);
            }
            catch (IOException)
            {
                // Client disconnected
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error processing command");
                var errorResponse = JsonSerializer.Serialize(new PluginResponse
                {
                    Success = false,
                    Error = ex.Message
                });
                await writer.WriteLineAsync(errorResponse).ConfigureAwait(false);
            }
        }
    }

    private async Task<string> ProcessCommandAsync(string commandJson, CancellationToken ct)
    {
        var command = JsonSerializer.Deserialize<PluginCommand>(commandJson);
        if (command is null)
        {
            return JsonSerializer.Serialize(new PluginResponse
            {
                Success = false,
                Error = "Invalid command format"
            });
        }

        _logger.LogDebug("Processing command: {Type}", command.Type);

        return command.Type switch
        {
            "execute" => await HandleExecuteAsync(command, ct).ConfigureAwait(false),
            "health" => await HandleHealthAsync(ct).ConfigureAwait(false),
            "manifest" => HandleManifest(),
            "shutdown" => HandleShutdown(),
            _ => JsonSerializer.Serialize(new PluginResponse
            {
                Success = false,
                Error = $"Unknown command type: {command.Type}"
            })
        };
    }

    private async Task<string> HandleExecuteAsync(PluginCommand command, CancellationToken ct)
    {
        if (command.Payload is null)
        {
            return JsonSerializer.Serialize(new PluginResponse
            {
                Success = false,
                Error = "Execute command requires payload"
            });
        }

        var input = JsonSerializer.Deserialize<ActionInput>(command.Payload.Value.GetRawText());
        if (input is null)
        {
            return JsonSerializer.Serialize(new PluginResponse
            {
                Success = false,
                Error = "Invalid action input"
            });
        }

        var result = await _executor.ExecuteAsync(input, ct).ConfigureAwait(false);

        return result.Match(
            output => JsonSerializer.Serialize(new PluginResponse
            {
                Success = true,
                Payload = JsonSerializer.SerializeToElement(output)
            }),
            error => JsonSerializer.Serialize(new PluginResponse
            {
                Success = false,
                Error = error.Message,
                ErrorCode = error.Code
            }));
    }

    private async Task<string> HandleHealthAsync(CancellationToken ct)
    {
        var result = await _executor.HealthCheckAsync(ct).ConfigureAwait(false);

        return result.Match(
            health => JsonSerializer.Serialize(new PluginResponse
            {
                Success = true,
                Payload = JsonSerializer.SerializeToElement(health)
            }),
            error => JsonSerializer.Serialize(new PluginResponse
            {
                Success = false,
                Error = error.Message
            }));
    }

    private string HandleManifest()
    {
        var result = _executor.GetManifest();

        return result.Match(
            manifest => JsonSerializer.Serialize(new PluginResponse
            {
                Success = true,
                Payload = JsonSerializer.SerializeToElement(manifest)
            }),
            error => JsonSerializer.Serialize(new PluginResponse
            {
                Success = false,
                Error = error.Message
            }));
    }

    private string HandleShutdown()
    {
        _logger.LogInformation("Shutdown command received");
        _ = Task.Run(async () =>
        {
            await Task.Delay(100);
            Environment.Exit(0);
        });

        return JsonSerializer.Serialize(new PluginResponse { Success = true });
    }
}

/// <summary>
/// Plugin IPC command.
/// </summary>
internal sealed class PluginCommand
{
    public string Type { get; set; } = string.Empty;
    public JsonElement? Payload { get; set; }
}

/// <summary>
/// Plugin IPC response.
/// </summary>
internal sealed class PluginResponse
{
    public bool Success { get; set; }
    public string? Error { get; set; }
    public string? ErrorCode { get; set; }
    public JsonElement? Payload { get; set; }
}

/// <summary>
/// Plugin context implementation for hosted plugins.
/// </summary>
internal sealed class HostPluginContext : IPluginContext
{
    private readonly string _pluginId;
    private readonly ILogger _internalLogger;
    private readonly HostPluginSecrets _secrets;
    private readonly HostPluginConfiguration _configuration;
    private readonly HostPluginHttpClientFactory _httpClientFactory;

    public string PluginId => _pluginId;
    public string DataDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "LaboMax",
        "plugins",
        _pluginId);

    public ILogger Logger => _internalLogger;
    public IPluginSecrets Secrets => _secrets;
    public IPluginConfiguration Configuration => _configuration;
    public IPluginHttpClientFactory HttpClientFactory => _httpClientFactory;

    public HostPluginContext(string pluginId, ILogger logger)
    {
        _pluginId = pluginId;
        _internalLogger = logger;
        _secrets = new HostPluginSecrets(DataDirectory);
        _configuration = new HostPluginConfiguration(DataDirectory);
        _httpClientFactory = new HostPluginHttpClientFactory();

        if (!Directory.Exists(DataDirectory))
        {
            Directory.CreateDirectory(DataDirectory);
        }
    }

    public Task<Result<T>> RequestCapabilityAsync<T>(string capabilityName, CancellationToken ct = default) where T : class
    {
        return Task.FromResult<Result<T>>(Error.NotFound($"Capability '{capabilityName}' not available"));
    }

    public Task<string?> GetSettingAsync(string key, CancellationToken ct = default)
    {
        var settingsPath = Path.Combine(DataDirectory, "settings.json");
        if (!File.Exists(settingsPath))
        {
            return Task.FromResult<string?>(null);
        }

        var json = File.ReadAllText(settingsPath);
        var settings = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
        return Task.FromResult(settings?.GetValueOrDefault(key));
    }

    public async Task SetSettingAsync(string key, string value, CancellationToken ct = default)
    {
        var settingsPath = Path.Combine(DataDirectory, "settings.json");
        var settings = new Dictionary<string, string>();

        if (File.Exists(settingsPath))
        {
            var json = await File.ReadAllTextAsync(settingsPath, ct);
            settings = JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? new();
        }

        settings[key] = value;
        await File.WriteAllTextAsync(
            settingsPath,
            JsonSerializer.Serialize(settings),
            ct);
    }
}

/// <summary>
/// Stub secrets implementation for hosted plugins.
/// </summary>
internal sealed class HostPluginSecrets : IPluginSecrets
{
    private readonly string _dataDirectory;

    public HostPluginSecrets(string dataDirectory)
    {
        _dataDirectory = dataDirectory;
    }

    public Task<Result<string>> GetAsync(string key, CancellationToken ct = default)
    {
        var secretsPath = Path.Combine(_dataDirectory, "secrets.json");
        if (!File.Exists(secretsPath))
        {
            return Task.FromResult<Result<string>>(Error.NotFound($"Secret '{key}' not found"));
        }

        var json = File.ReadAllText(secretsPath);
        var secrets = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
        var value = secrets?.GetValueOrDefault(key);
        if (value is null)
        {
            return Task.FromResult<Result<string>>(Error.NotFound($"Secret '{key}' not found"));
        }
        return Task.FromResult<Result<string>>(value);
    }

    public async Task<Result<Unit>> SetAsync(string key, string value, CancellationToken ct = default)
    {
        var secretsPath = Path.Combine(_dataDirectory, "secrets.json");
        var secrets = new Dictionary<string, string>();
        if (File.Exists(secretsPath))
        {
            var json = await File.ReadAllTextAsync(secretsPath, ct);
            secrets = JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? new();
        }
        secrets[key] = value;
        await File.WriteAllTextAsync(secretsPath, JsonSerializer.Serialize(secrets), ct);
        return Unit.Value;
    }

    public Task<bool> ExistsAsync(string key, CancellationToken ct = default)
    {
        var secretsPath = Path.Combine(_dataDirectory, "secrets.json");
        if (!File.Exists(secretsPath))
        {
            return Task.FromResult(false);
        }
        var json = File.ReadAllText(secretsPath);
        var secrets = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
        return Task.FromResult(secrets?.ContainsKey(key) ?? false);
    }
}

/// <summary>
/// Stub configuration implementation for hosted plugins.
/// </summary>
internal sealed class HostPluginConfiguration : IPluginConfiguration
{
    private readonly string _dataDirectory;
    private Dictionary<string, object>? _config;

    public HostPluginConfiguration(string dataDirectory)
    {
        _dataDirectory = dataDirectory;
    }

    private void EnsureLoaded()
    {
        if (_config is not null) return;
        var configPath = Path.Combine(_dataDirectory, "config.json");
        if (File.Exists(configPath))
        {
            var json = File.ReadAllText(configPath);
            _config = JsonSerializer.Deserialize<Dictionary<string, object>>(json) ?? new();
        }
        else
        {
            _config = new();
        }
    }

    public T? Get<T>(string key)
    {
        EnsureLoaded();
        if (_config!.TryGetValue(key, out var value))
        {
            if (value is JsonElement element)
            {
                return JsonSerializer.Deserialize<T>(element.GetRawText());
            }
            if (value is T typed)
            {
                return typed;
            }
        }
        return default;
    }

    public T GetRequired<T>(string key)
    {
        var value = Get<T>(key);
        if (value is null)
        {
            throw new InvalidOperationException($"Required configuration '{key}' not found");
        }
        return value;
    }

    public IReadOnlyDictionary<string, object> GetAll()
    {
        EnsureLoaded();
        return _config!;
    }

    public T Bind<T>() where T : new()
    {
        EnsureLoaded();
        var json = JsonSerializer.Serialize(_config);
        return JsonSerializer.Deserialize<T>(json) ?? new T();
    }
}

/// <summary>
/// HTTP client factory for hosted plugins.
/// </summary>
internal sealed class HostPluginHttpClientFactory : IPluginHttpClientFactory
{
    private readonly HttpClient _defaultClient = new();

    public HttpClient CreateClient(string? name = null)
    {
        return _defaultClient;
    }
}
