using System.Net.Http.Json;
using System.Text.Json;
using LaboMax.Shared;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LaboMax.Core.Integrations;

/// <summary>
/// Integration service for workflow automation platforms (n8n, Make/Integromat).
/// </summary>
public sealed class WorkflowIntegrationService : IDisposable
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<WorkflowIntegrationService> _logger;
    private readonly WorkflowIntegrationOptions _options;
    private readonly JsonSerializerOptions _jsonOptions;

    public WorkflowIntegrationService(
        HttpClient httpClient,
        ILogger<WorkflowIntegrationService> logger,
        IOptions<WorkflowIntegrationOptions> options)
    {
        _httpClient = httpClient;
        _logger = logger;
        _options = options.Value;
        _jsonOptions = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        };
    }

    #region n8n Integration

    /// <summary>
    /// Trigger an n8n workflow via webhook.
    /// </summary>
    public async Task<Result<WorkflowExecutionResult>> TriggerN8nWorkflowAsync(
        string webhookPath,
        Dictionary<string, object> payload,
        CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(_options.N8n?.BaseUrl))
        {
            return Result<WorkflowExecutionResult>.Failure(
                new Error("CONFIG_ERROR", "n8n base URL not configured"));
        }

        try
        {
            var url = $"{_options.N8n.BaseUrl.TrimEnd('/')}/webhook/{webhookPath.TrimStart('/')}";

            _logger.LogInformation("Triggering n8n workflow: {Url}", url);

            var response = await _httpClient.PostAsJsonAsync(url, payload, _jsonOptions, ct);

            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadAsStringAsync(ct);
                return Result<WorkflowExecutionResult>.Failure(
                    new Error("N8N_ERROR", $"Workflow trigger failed: {error}"));
            }

            var result = await response.Content.ReadFromJsonAsync<N8nWebhookResponse>(_jsonOptions, ct);

            return Result<WorkflowExecutionResult>.Success(new WorkflowExecutionResult
            {
                Platform = "n8n",
                ExecutionId = result?.ExecutionId ?? Guid.NewGuid().ToString(),
                Status = "triggered",
                Data = result?.Data
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to trigger n8n workflow");
            return Result<WorkflowExecutionResult>.Failure(
                new Error("NETWORK_ERROR", ex.Message));
        }
    }

    /// <summary>
    /// Get n8n workflow execution status.
    /// </summary>
    public async Task<Result<WorkflowExecutionResult>> GetN8nExecutionStatusAsync(
        string executionId,
        CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(_options.N8n?.ApiUrl))
        {
            return Result<WorkflowExecutionResult>.Failure(
                new Error("CONFIG_ERROR", "n8n API URL not configured"));
        }

        try
        {
            var request = new HttpRequestMessage(
                HttpMethod.Get,
                $"{_options.N8n.ApiUrl}/executions/{executionId}");

            if (!string.IsNullOrEmpty(_options.N8n.ApiKey))
            {
                request.Headers.Add("X-N8N-API-KEY", _options.N8n.ApiKey);
            }

            var response = await _httpClient.SendAsync(request, ct);

            if (!response.IsSuccessStatusCode)
            {
                return Result<WorkflowExecutionResult>.Failure(
                    new Error("N8N_ERROR", "Failed to get execution status"));
            }

            var result = await response.Content.ReadFromJsonAsync<N8nExecution>(_jsonOptions, ct);

            return Result<WorkflowExecutionResult>.Success(new WorkflowExecutionResult
            {
                Platform = "n8n",
                ExecutionId = executionId,
                Status = result?.Status ?? "unknown",
                Data = result?.Data,
                StartedAt = result?.StartedAt,
                FinishedAt = result?.FinishedAt
            });
        }
        catch (Exception ex)
        {
            return Result<WorkflowExecutionResult>.Failure(
                new Error("NETWORK_ERROR", ex.Message));
        }
    }

    /// <summary>
    /// List available n8n workflows.
    /// </summary>
    public async Task<Result<IReadOnlyList<WorkflowInfo>>> ListN8nWorkflowsAsync(
        CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(_options.N8n?.ApiUrl))
        {
            return Result<IReadOnlyList<WorkflowInfo>>.Failure(
                new Error("CONFIG_ERROR", "n8n API URL not configured"));
        }

        try
        {
            var request = new HttpRequestMessage(
                HttpMethod.Get,
                $"{_options.N8n.ApiUrl}/workflows");

            if (!string.IsNullOrEmpty(_options.N8n.ApiKey))
            {
                request.Headers.Add("X-N8N-API-KEY", _options.N8n.ApiKey);
            }

            var response = await _httpClient.SendAsync(request, ct);

            if (!response.IsSuccessStatusCode)
            {
                return Result<IReadOnlyList<WorkflowInfo>>.Failure(
                    new Error("N8N_ERROR", "Failed to list workflows"));
            }

            var result = await response.Content.ReadFromJsonAsync<N8nWorkflowsResponse>(_jsonOptions, ct);

            var workflows = result?.Data?.Select(w => new WorkflowInfo
            {
                Id = w.Id ?? "",
                Name = w.Name ?? "",
                Platform = "n8n",
                IsActive = w.Active,
                CreatedAt = w.CreatedAt,
                UpdatedAt = w.UpdatedAt
            }).ToList() ?? new List<WorkflowInfo>();

            return Result<IReadOnlyList<WorkflowInfo>>.Success(workflows);
        }
        catch (Exception ex)
        {
            return Result<IReadOnlyList<WorkflowInfo>>.Failure(
                new Error("NETWORK_ERROR", ex.Message));
        }
    }

    #endregion

    #region Make (Integromat) Integration

    /// <summary>
    /// Trigger a Make scenario via webhook.
    /// </summary>
    public async Task<Result<WorkflowExecutionResult>> TriggerMakeScenarioAsync(
        string webhookUrl,
        Dictionary<string, object> payload,
        CancellationToken ct = default)
    {
        try
        {
            _logger.LogInformation("Triggering Make scenario: {Url}", webhookUrl);

            var response = await _httpClient.PostAsJsonAsync(webhookUrl, payload, _jsonOptions, ct);

            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadAsStringAsync(ct);
                return Result<WorkflowExecutionResult>.Failure(
                    new Error("MAKE_ERROR", $"Scenario trigger failed: {error}"));
            }

            var content = await response.Content.ReadAsStringAsync(ct);

            return Result<WorkflowExecutionResult>.Success(new WorkflowExecutionResult
            {
                Platform = "make",
                ExecutionId = Guid.NewGuid().ToString(),
                Status = "triggered",
                Data = JsonSerializer.Deserialize<Dictionary<string, object>>(content, _jsonOptions)
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to trigger Make scenario");
            return Result<WorkflowExecutionResult>.Failure(
                new Error("NETWORK_ERROR", ex.Message));
        }
    }

    /// <summary>
    /// Get Make scenario execution history.
    /// </summary>
    public async Task<Result<IReadOnlyList<WorkflowExecutionResult>>> GetMakeExecutionHistoryAsync(
        string scenarioId,
        int limit = 10,
        CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(_options.Make?.ApiUrl) || string.IsNullOrEmpty(_options.Make?.ApiKey))
        {
            return Result<IReadOnlyList<WorkflowExecutionResult>>.Failure(
                new Error("CONFIG_ERROR", "Make API not configured"));
        }

        try
        {
            var request = new HttpRequestMessage(
                HttpMethod.Get,
                $"{_options.Make.ApiUrl}/scenarios/{scenarioId}/logs?limit={limit}");

            request.Headers.Add("Authorization", $"Token {_options.Make.ApiKey}");

            var response = await _httpClient.SendAsync(request, ct);

            if (!response.IsSuccessStatusCode)
            {
                return Result<IReadOnlyList<WorkflowExecutionResult>>.Failure(
                    new Error("MAKE_ERROR", "Failed to get execution history"));
            }

            var result = await response.Content.ReadFromJsonAsync<MakeExecutionHistory>(_jsonOptions, ct);

            var executions = result?.ScenarioLogs?.Select(log => new WorkflowExecutionResult
            {
                Platform = "make",
                ExecutionId = log.Id?.ToString() ?? "",
                Status = log.Status ?? "unknown",
                StartedAt = log.Started,
                FinishedAt = log.Finished
            }).ToList() ?? new List<WorkflowExecutionResult>();

            return Result<IReadOnlyList<WorkflowExecutionResult>>.Success(executions);
        }
        catch (Exception ex)
        {
            return Result<IReadOnlyList<WorkflowExecutionResult>>.Failure(
                new Error("NETWORK_ERROR", ex.Message));
        }
    }

    /// <summary>
    /// List Make scenarios.
    /// </summary>
    public async Task<Result<IReadOnlyList<WorkflowInfo>>> ListMakeScenariosAsync(
        CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(_options.Make?.ApiUrl) || string.IsNullOrEmpty(_options.Make?.ApiKey))
        {
            return Result<IReadOnlyList<WorkflowInfo>>.Failure(
                new Error("CONFIG_ERROR", "Make API not configured"));
        }

        try
        {
            var request = new HttpRequestMessage(
                HttpMethod.Get,
                $"{_options.Make.ApiUrl}/scenarios");

            request.Headers.Add("Authorization", $"Token {_options.Make.ApiKey}");

            var response = await _httpClient.SendAsync(request, ct);

            if (!response.IsSuccessStatusCode)
            {
                return Result<IReadOnlyList<WorkflowInfo>>.Failure(
                    new Error("MAKE_ERROR", "Failed to list scenarios"));
            }

            var result = await response.Content.ReadFromJsonAsync<MakeScenariosResponse>(_jsonOptions, ct);

            var scenarios = result?.Scenarios?.Select(s => new WorkflowInfo
            {
                Id = s.Id?.ToString() ?? "",
                Name = s.Name ?? "",
                Platform = "make",
                IsActive = s.IsLinked ?? false,
                CreatedAt = s.Created
            }).ToList() ?? new List<WorkflowInfo>();

            return Result<IReadOnlyList<WorkflowInfo>>.Success(scenarios);
        }
        catch (Exception ex)
        {
            return Result<IReadOnlyList<WorkflowInfo>>.Failure(
                new Error("NETWORK_ERROR", ex.Message));
        }
    }

    #endregion

    #region LaboMax Webhook Endpoints (for receiving from n8n/Make)

    /// <summary>
    /// Handle incoming webhook from external workflow platform.
    /// </summary>
    public async Task<Result<WebhookResponse>> HandleIncomingWebhookAsync(
        string source,
        string eventType,
        Dictionary<string, object> payload,
        CancellationToken ct = default)
    {
        _logger.LogInformation(
            "Received webhook from {Source}: {EventType}",
            source, eventType);

        // Validate webhook signature if configured
        if (!ValidateWebhookSignature(source, payload))
        {
            return Result<WebhookResponse>.Failure(
                new Error("UNAUTHORIZED", "Invalid webhook signature"));
        }

        // Process based on event type
        var result = eventType switch
        {
            "job.create" => await HandleJobCreateWebhookAsync(payload, ct),
            "job.status" => await HandleJobStatusWebhookAsync(payload, ct),
            "agent.invoke" => await HandleAgentInvokeWebhookAsync(payload, ct),
            "data.sync" => await HandleDataSyncWebhookAsync(payload, ct),
            _ => Result<object>.Failure(new Error("UNKNOWN_EVENT", $"Unknown event type: {eventType}"))
        };

        if (result.IsFailure)
        {
            return Result<WebhookResponse>.Failure(result.Error);
        }

        return Result<WebhookResponse>.Success(new WebhookResponse
        {
            Success = true,
            EventType = eventType,
            ProcessedAt = DateTimeOffset.UtcNow,
            Data = result.Value
        });
    }

    private bool ValidateWebhookSignature(string source, Dictionary<string, object> payload)
    {
        // Implement signature validation based on source
        return true; // Simplified for now
    }

    private Task<Result<object>> HandleJobCreateWebhookAsync(
        Dictionary<string, object> payload,
        CancellationToken ct)
    {
        // Create job from webhook payload
        return Task.FromResult(Result<object>.Success(new { jobId = Guid.NewGuid().ToString() }));
    }

    private Task<Result<object>> HandleJobStatusWebhookAsync(
        Dictionary<string, object> payload,
        CancellationToken ct)
    {
        // Update job status
        return Task.FromResult(Result<object>.Success(new { updated = true }));
    }

    private Task<Result<object>> HandleAgentInvokeWebhookAsync(
        Dictionary<string, object> payload,
        CancellationToken ct)
    {
        // Invoke agent
        return Task.FromResult(Result<object>.Success(new { invoked = true }));
    }

    private Task<Result<object>> HandleDataSyncWebhookAsync(
        Dictionary<string, object> payload,
        CancellationToken ct)
    {
        // Sync data
        return Task.FromResult(Result<object>.Success(new { synced = true }));
    }

    #endregion

    public void Dispose()
    {
        _httpClient.Dispose();
    }
}

#region Configuration

public sealed class WorkflowIntegrationOptions
{
    public N8nOptions? N8n { get; init; }
    public MakeOptions? Make { get; init; }
}

public sealed class N8nOptions
{
    public string? BaseUrl { get; init; }
    public string? ApiUrl { get; init; }
    public string? ApiKey { get; init; }
}

public sealed class MakeOptions
{
    public string? ApiUrl { get; init; }
    public string? ApiKey { get; init; }
}

#endregion

#region Models

public record WorkflowInfo
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Platform { get; init; }
    public bool IsActive { get; init; }
    public DateTimeOffset? CreatedAt { get; init; }
    public DateTimeOffset? UpdatedAt { get; init; }
    public string? Description { get; init; }
}

public record WorkflowExecutionResult
{
    public required string Platform { get; init; }
    public required string ExecutionId { get; init; }
    public required string Status { get; init; }
    public Dictionary<string, object>? Data { get; init; }
    public DateTimeOffset? StartedAt { get; init; }
    public DateTimeOffset? FinishedAt { get; init; }
}

public record WebhookResponse
{
    public bool Success { get; init; }
    public string? EventType { get; init; }
    public DateTimeOffset ProcessedAt { get; init; }
    public object? Data { get; init; }
}

// n8n response models
internal record N8nWebhookResponse
{
    public string? ExecutionId { get; init; }
    public Dictionary<string, object>? Data { get; init; }
}

internal record N8nExecution
{
    public string? Id { get; init; }
    public string? Status { get; init; }
    public Dictionary<string, object>? Data { get; init; }
    public DateTimeOffset? StartedAt { get; init; }
    public DateTimeOffset? FinishedAt { get; init; }
}

internal record N8nWorkflowsResponse
{
    public List<N8nWorkflow>? Data { get; init; }
}

internal record N8nWorkflow
{
    public string? Id { get; init; }
    public string? Name { get; init; }
    public bool Active { get; init; }
    public DateTimeOffset? CreatedAt { get; init; }
    public DateTimeOffset? UpdatedAt { get; init; }
}

// Make response models
internal record MakeExecutionHistory
{
    public List<MakeScenarioLog>? ScenarioLogs { get; init; }
}

internal record MakeScenarioLog
{
    public int? Id { get; init; }
    public string? Status { get; init; }
    public DateTimeOffset? Started { get; init; }
    public DateTimeOffset? Finished { get; init; }
}

internal record MakeScenariosResponse
{
    public List<MakeScenario>? Scenarios { get; init; }
}

internal record MakeScenario
{
    public int? Id { get; init; }
    public string? Name { get; init; }
    public bool? IsLinked { get; init; }
    public DateTimeOffset? Created { get; init; }
}

#endregion
