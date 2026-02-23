using LaboMax.Shared.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Net.Http.Json;
using System.Text.Json;

namespace LaboMax.Worker.Services;

/// <summary>
/// Client for communicating with Core service.
/// </summary>
/// <remarks>
/// Architecture: HTTP/gRPC client for Core communication.
/// Thread Safety: Thread-safe.
/// </remarks>
public sealed class CoreClient
{
    private readonly ILogger<CoreClient> _logger;
    private readonly WorkerOptions _options;
    private readonly HttpClient _httpClient;

    public CoreClient(
        ILogger<CoreClient> logger,
        IOptions<WorkerOptions> options)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _options = options?.Value ?? throw new ArgumentNullException(nameof(options));

        _httpClient = new HttpClient
        {
            BaseAddress = new Uri(_options.CoreAddress),
            Timeout = TimeSpan.FromSeconds(30)
        };
    }

    /// <summary>
    /// Registers this worker with Core.
    /// </summary>
    public async Task RegisterWorkerAsync(
        string workerId,
        int maxCapacity,
        CancellationToken ct = default)
    {
        var request = new
        {
            WorkerId = workerId,
            MaxCapacity = maxCapacity,
            Capabilities = new[] { "plugin_execution", "browser_automation" }
        };

        var response = await _httpClient.PostAsJsonAsync("/api/workers/register", request, ct)
            .ConfigureAwait(false);

        response.EnsureSuccessStatusCode();
        _logger.LogDebug("Registered worker {WorkerId} with Core", workerId);
    }

    /// <summary>
    /// Deregisters this worker from Core.
    /// </summary>
    public async Task DeregisterWorkerAsync(string workerId, CancellationToken ct = default)
    {
        var response = await _httpClient.DeleteAsync($"/api/workers/{workerId}", ct)
            .ConfigureAwait(false);

        if (response.IsSuccessStatusCode)
        {
            _logger.LogDebug("Deregistered worker {WorkerId} from Core", workerId);
        }
    }

    /// <summary>
    /// Sends heartbeat to Core.
    /// </summary>
    public async Task SendHeartbeatAsync(WorkerHealth health, CancellationToken ct = default)
    {
        var response = await _httpClient.PostAsJsonAsync("/api/workers/heartbeat", health, ct)
            .ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning("Heartbeat failed: {StatusCode}", response.StatusCode);
        }
    }

    /// <summary>
    /// Requests work from Core.
    /// </summary>
    public async Task<WorkItem?> RequestWorkAsync(
        string workerId,
        int availableCapacity,
        CancellationToken ct = default)
    {
        var request = new
        {
            WorkerId = workerId,
            AvailableCapacity = availableCapacity
        };

        var response = await _httpClient.PostAsJsonAsync("/api/workers/request-work", request, ct)
            .ConfigureAwait(false);

        if (response.StatusCode == System.Net.HttpStatusCode.NoContent)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();

        var workItem = await response.Content.ReadFromJsonAsync<WorkItem>(ct)
            .ConfigureAwait(false);

        return workItem;
    }

    /// <summary>
    /// Reports successful task completion to Core.
    /// </summary>
    public async Task ReportSuccessAsync(
        string workId,
        ActionOutput output,
        CancellationToken ct = default)
    {
        var request = new
        {
            WorkId = workId,
            Success = true,
            Output = output
        };

        var response = await _httpClient.PostAsJsonAsync("/api/workers/report", request, ct)
            .ConfigureAwait(false);

        response.EnsureSuccessStatusCode();
    }

    /// <summary>
    /// Reports task failure to Core.
    /// </summary>
    public async Task ReportFailureAsync(
        string workId,
        string error,
        CancellationToken ct = default)
    {
        var request = new
        {
            WorkId = workId,
            Success = false,
            Error = error
        };

        var response = await _httpClient.PostAsJsonAsync("/api/workers/report", request, ct)
            .ConfigureAwait(false);

        response.EnsureSuccessStatusCode();
    }
}
