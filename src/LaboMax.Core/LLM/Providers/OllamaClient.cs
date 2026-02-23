using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using LaboMax.Shared;
using LaboMax.Shared.Interfaces;
using LaboMax.Shared.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LaboMax.Core.LLM.Providers;

/// <summary>
/// Ollama local LLM client supporting various open-source models.
/// </summary>
public sealed class OllamaClient : ILlmClient, IDisposable
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<OllamaClient> _logger;
    private readonly OllamaOptions _options;
    private readonly JsonSerializerOptions _jsonOptions;

    private const string DefaultBaseUrl = "http://localhost:11434";

    public string ProviderId => "ollama";
    public IReadOnlyList<string> SupportedModels { get; private set; } = [];

    public OllamaClient(
        HttpClient httpClient,
        ILogger<OllamaClient> logger,
        IOptions<OllamaOptions> options)
    {
        _httpClient = httpClient;
        _logger = logger;
        _options = options.Value;

        _httpClient.BaseAddress = new Uri(_options.BaseUrl ?? DefaultBaseUrl);
        _httpClient.Timeout = TimeSpan.FromMinutes(10); // Local models can be slow

        _jsonOptions = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        // Try to fetch available models on initialization
        _ = RefreshModelsAsync();
    }

    private async Task RefreshModelsAsync()
    {
        try
        {
            var response = await _httpClient.GetAsync("/api/tags");
            if (response.IsSuccessStatusCode)
            {
                var result = await response.Content.ReadFromJsonAsync<OllamaTagsResponse>(_jsonOptions);
                SupportedModels = result?.Models?.Select(m => m.Name ?? "").ToList() ?? [];
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to fetch Ollama models");
        }
    }

    public async Task<Result<LlmResponse>> CompleteAsync(
        LlmRequest request,
        CancellationToken ct = default)
    {
        try
        {
            var ollamaRequest = MapToOllamaRequest(request);

            var response = await _httpClient.PostAsJsonAsync(
                "/api/chat",
                ollamaRequest,
                _jsonOptions,
                ct);

            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadAsStringAsync(ct);
                _logger.LogError("Ollama API error: {StatusCode} - {Error}",
                    response.StatusCode, error);

                return Result<LlmResponse>.Failure(new Error(
                    "OLLAMA_ERROR",
                    $"Ollama API returned {response.StatusCode}: {error}"));
            }

            var result = await response.Content.ReadFromJsonAsync<OllamaResponse>(_jsonOptions, ct);

            if (result is null)
            {
                return Result<LlmResponse>.Failure(new Error(
                    "PARSE_ERROR",
                    "Failed to parse Ollama response"));
            }

            return Result<LlmResponse>.Success(MapToLlmResponse(result, request.Model));
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "Ollama request failed - is Ollama running?");
            return Result<LlmResponse>.Failure(new Error(
                "NETWORK_ERROR",
                $"Cannot connect to Ollama: {ex.Message}"));
        }
        catch (TaskCanceledException) when (ct.IsCancellationRequested)
        {
            return Result<LlmResponse>.Failure(new Error("CANCELLED", "Request was cancelled"));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error calling Ollama");
            return Result<LlmResponse>.Failure(new Error("INTERNAL_ERROR", ex.Message));
        }
    }

    public async IAsyncEnumerable<Result<LlmStreamChunk>> StreamAsync(
        LlmRequest request,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        OllamaChatRequest ollamaRequest;
        HttpResponseMessage? response = null;
        Result<LlmStreamChunk>? errorResult = null;

        try
        {
            ollamaRequest = MapToOllamaRequest(request);
            ollamaRequest.Stream = true;

            var httpRequest = new HttpRequestMessage(HttpMethod.Post, "/api/chat")
            {
                Content = new StringContent(
                    JsonSerializer.Serialize(ollamaRequest, _jsonOptions),
                    Encoding.UTF8,
                    "application/json")
            };

            response = await _httpClient.SendAsync(
                httpRequest,
                HttpCompletionOption.ResponseHeadersRead,
                ct);

            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadAsStringAsync(ct);
                errorResult = Result<LlmStreamChunk>.Failure(new Error(
                    "OLLAMA_ERROR",
                    $"Ollama API returned {response.StatusCode}: {error}"));
            }
        }
        catch (Exception ex)
        {
            errorResult = Result<LlmStreamChunk>.Failure(new Error("NETWORK_ERROR", ex.Message));
        }

        if (errorResult.HasValue)
        {
            yield return errorResult.Value;
            yield break;
        }

        if (response is null)
        {
            yield return Result<LlmStreamChunk>.Failure(new Error("NETWORK_ERROR", "No response received"));
            yield break;
        }

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var reader = new StreamReader(stream);

        while (!reader.EndOfStream && !ct.IsCancellationRequested)
        {
            var line = await reader.ReadLineAsync(ct);

            if (string.IsNullOrEmpty(line))
                continue;

            OllamaStreamResponse? chunk;
            try
            {
                chunk = JsonSerializer.Deserialize<OllamaStreamResponse>(line, _jsonOptions);
            }
            catch
            {
                continue;
            }

            if (chunk is null) continue;

            var llmChunk = new LlmStreamChunk
            {
                Content = chunk.Message?.Content,
                Model = chunk.Model
            };

            if (chunk.Done)
            {
                llmChunk = llmChunk with
                {
                    FinishReason = "stop",
                    Usage = new LlmUsage
                    {
                        PromptTokens = chunk.PromptEvalCount ?? 0,
                        CompletionTokens = chunk.EvalCount ?? 0,
                        TotalTokens = (chunk.PromptEvalCount ?? 0) + (chunk.EvalCount ?? 0)
                    }
                };
            }

            // Handle tool calls if present
            if (chunk.Message?.ToolCalls is { Count: > 0 })
            {
                llmChunk = llmChunk with
                {
                    ToolCalls = chunk.Message.ToolCalls.Select(tc => new LlmToolCall
                    {
                        Id = Guid.NewGuid().ToString(),
                        Name = tc.Function?.Name ?? "",
                        Arguments = tc.Function?.Arguments ?? new()
                    }).ToList()
                };
            }

            yield return Result<LlmStreamChunk>.Success(llmChunk);
        }
    }

    public async Task<Result<LlmEmbedding[]>> EmbedAsync(
        string[] texts,
        string? modelId = null,
        CancellationToken ct = default)
    {
        try
        {
            var modelName = modelId ?? _options.DefaultEmbeddingModel ?? "nomic-embed-text";
            var embeddings = new List<LlmEmbedding>();

            foreach (var text in texts)
            {
                var request = new OllamaEmbeddingRequest
                {
                    Model = modelName,
                    Prompt = text
                };

                var response = await _httpClient.PostAsJsonAsync(
                    "/api/embeddings",
                    request,
                    _jsonOptions,
                    ct);

                if (!response.IsSuccessStatusCode)
                {
                    var error = await response.Content.ReadAsStringAsync(ct);
                    return Result<LlmEmbedding[]>.Failure(new Error(
                        "OLLAMA_ERROR",
                        $"Embedding request failed: {error}"));
                }

                var result = await response.Content.ReadFromJsonAsync<OllamaEmbeddingResponse>(_jsonOptions, ct);

                if (result?.Embedding is null)
                {
                    return Result<LlmEmbedding[]>.Failure(new Error(
                        "PARSE_ERROR",
                        "Failed to parse embedding response"));
                }

                embeddings.Add(new LlmEmbedding
                {
                    Vector = result.Embedding,
                    Model = modelName,
                    TokensUsed = 0 // Ollama doesn't report token usage for embeddings
                });
            }

            return Result<LlmEmbedding[]>.Success(embeddings.ToArray());
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Embedding request failed");
            return Result<LlmEmbedding[]>.Failure(new Error("INTERNAL_ERROR", ex.Message));
        }
    }

    public async Task<bool> IsAvailableAsync(CancellationToken ct = default)
    {
        try
        {
            var response = await _httpClient.GetAsync("/api/tags", ct);
            return response.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Pull a model from the Ollama library.
    /// </summary>
    public async Task<Result<Unit>> PullModelAsync(
        string modelName,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        try
        {
            var request = new OllamaPullRequest { Name = modelName };

            var httpRequest = new HttpRequestMessage(HttpMethod.Post, "/api/pull")
            {
                Content = new StringContent(
                    JsonSerializer.Serialize(request, _jsonOptions),
                    Encoding.UTF8,
                    "application/json")
            };

            var response = await _httpClient.SendAsync(
                httpRequest,
                HttpCompletionOption.ResponseHeadersRead,
                ct);

            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadAsStringAsync(ct);
                return Result<Unit>.Failure(new Error("OLLAMA_ERROR", error));
            }

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var reader = new StreamReader(stream);

            while (!reader.EndOfStream && !ct.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(ct);
                if (string.IsNullOrEmpty(line)) continue;

                try
                {
                    var pullStatus = JsonSerializer.Deserialize<OllamaPullStatus>(line, _jsonOptions);
                    if (pullStatus?.Total > 0)
                    {
                        progress?.Report((double)pullStatus.Completed / pullStatus.Total);
                    }
                }
                catch { }
            }

            await RefreshModelsAsync();
            return Result<Unit>.Success(Unit.Value);
        }
        catch (Exception ex)
        {
            return Result<Unit>.Failure(new Error("INTERNAL_ERROR", ex.Message));
        }
    }

    private OllamaChatRequest MapToOllamaRequest(LlmRequest request)
    {
        var messages = request.Messages.Select(m => new OllamaMessage
        {
            Role = m.Role == "tool" ? "assistant" : m.Role,
            Content = m.Content ?? ""
        }).ToList();

        var tools = request.Tools?.Select(t => new OllamaTool
        {
            Type = "function",
            Function = new OllamaFunction
            {
                Name = t.Name,
                Description = t.Description,
                Parameters = t.Parameters
            }
        }).ToList();

        return new OllamaChatRequest
        {
            Model = request.Model,
            Messages = messages,
            Tools = tools,
            Options = new OllamaModelOptions
            {
                Temperature = request.Temperature,
                NumPredict = request.MaxTokens,
                TopP = request.TopP,
                Stop = request.Stop?.ToList()
            },
            Format = request.JsonMode ? "json" : null
        };
    }

    private LlmResponse MapToLlmResponse(OllamaResponse response, string model)
    {
        var toolCalls = response.Message?.ToolCalls?.Select(tc => new LlmToolCall
        {
            Id = Guid.NewGuid().ToString(),
            Name = tc.Function?.Name ?? "",
            Arguments = tc.Function?.Arguments ?? new()
        }).ToList();

        return new LlmResponse
        {
            Content = response.Message?.Content,
            ToolCalls = toolCalls?.Count > 0 ? toolCalls : null,
            FinishReason = response.DoneReason ?? "stop",
            Model = response.Model ?? model,
            Usage = new LlmUsage
            {
                PromptTokens = response.PromptEvalCount ?? 0,
                CompletionTokens = response.EvalCount ?? 0,
                TotalTokens = (response.PromptEvalCount ?? 0) + (response.EvalCount ?? 0)
            }
        };
    }

    public void Dispose()
    {
        _httpClient.Dispose();
    }
}

#region Ollama Models

public sealed class OllamaOptions
{
    public string? BaseUrl { get; init; }
    public string? DefaultModel { get; init; }
    public string? DefaultEmbeddingModel { get; init; }
}

public sealed class OllamaChatRequest
{
    public required string Model { get; init; }
    public required List<OllamaMessage> Messages { get; init; }
    public List<OllamaTool>? Tools { get; init; }
    public OllamaModelOptions? Options { get; init; }
    public string? Format { get; init; }
    public bool Stream { get; set; }
}

public sealed class OllamaMessage
{
    public required string Role { get; init; }
    public required string Content { get; init; }
    public List<OllamaToolCall>? ToolCalls { get; init; }
}

public sealed class OllamaTool
{
    public required string Type { get; init; }
    public required OllamaFunction Function { get; init; }
}

public sealed class OllamaFunction
{
    public required string Name { get; init; }
    public string? Description { get; init; }
    public object? Parameters { get; init; }
}

public sealed class OllamaToolCall
{
    public OllamaFunctionCall? Function { get; init; }
}

public sealed class OllamaFunctionCall
{
    public string? Name { get; init; }
    public Dictionary<string, object>? Arguments { get; init; }
}

public sealed class OllamaModelOptions
{
    public double? Temperature { get; init; }
    public int? NumPredict { get; init; }
    public double? TopP { get; init; }
    public List<string>? Stop { get; init; }
}

public sealed class OllamaResponse
{
    public string? Model { get; init; }
    public OllamaMessage? Message { get; init; }
    public bool Done { get; init; }
    public string? DoneReason { get; init; }
    public int? PromptEvalCount { get; init; }
    public int? EvalCount { get; init; }
    public long? TotalDuration { get; init; }
    public long? LoadDuration { get; init; }
    public long? PromptEvalDuration { get; init; }
    public long? EvalDuration { get; init; }
}

public sealed class OllamaStreamResponse
{
    public string? Model { get; init; }
    public OllamaMessage? Message { get; init; }
    public bool Done { get; init; }
    public int? PromptEvalCount { get; init; }
    public int? EvalCount { get; init; }
}

public sealed class OllamaTagsResponse
{
    public List<OllamaModelInfo>? Models { get; init; }
}

public sealed class OllamaModelInfo
{
    public string? Name { get; init; }
    public string? ModifiedAt { get; init; }
    public long Size { get; init; }
    public string? Digest { get; init; }
}

public sealed class OllamaEmbeddingRequest
{
    public required string Model { get; init; }
    public required string Prompt { get; init; }
}

public sealed class OllamaEmbeddingResponse
{
    public float[]? Embedding { get; init; }
}

public sealed class OllamaPullRequest
{
    public required string Name { get; init; }
}

public sealed class OllamaPullStatus
{
    public string? Status { get; init; }
    public string? Digest { get; init; }
    public long Total { get; init; }
    public long Completed { get; init; }
}

#endregion
