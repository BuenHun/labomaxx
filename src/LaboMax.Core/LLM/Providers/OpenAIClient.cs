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
/// OpenAI API client implementation supporting GPT-4, GPT-4 Turbo, and GPT-3.5.
/// </summary>
public sealed class OpenAIClient : ILlmClient, IDisposable
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<OpenAIClient> _logger;
    private readonly OpenAIOptions _options;
    private readonly JsonSerializerOptions _jsonOptions;

    private const string DefaultBaseUrl = "https://api.openai.com/v1";

    public string ProviderId => "openai";
    public IReadOnlyList<string> SupportedModels => _options.SupportedModels;

    public OpenAIClient(
        HttpClient httpClient,
        ILogger<OpenAIClient> logger,
        IOptions<OpenAIOptions> options)
    {
        _httpClient = httpClient;
        _logger = logger;
        _options = options.Value;

        _httpClient.BaseAddress = new Uri(_options.BaseUrl ?? DefaultBaseUrl);
        _httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {_options.ApiKey}");

        if (!string.IsNullOrEmpty(_options.Organization))
        {
            _httpClient.DefaultRequestHeaders.Add("OpenAI-Organization", _options.Organization);
        }

        _jsonOptions = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };
    }

    public async Task<Result<LlmResponse>> CompleteAsync(
        LlmRequest request,
        CancellationToken ct = default)
    {
        try
        {
            var openAiRequest = MapToOpenAIRequest(request);

            var response = await _httpClient.PostAsJsonAsync(
                "chat/completions",
                openAiRequest,
                _jsonOptions,
                ct);

            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadAsStringAsync(ct);
                _logger.LogError("OpenAI API error: {StatusCode} - {Error}",
                    response.StatusCode, error);

                return Result<LlmResponse>.Failure(new Error(
                    "OPENAI_ERROR",
                    $"OpenAI API returned {response.StatusCode}: {error}"));
            }

            var result = await response.Content.ReadFromJsonAsync<OpenAIResponse>(_jsonOptions, ct);

            if (result is null)
            {
                return Result<LlmResponse>.Failure(new Error(
                    "PARSE_ERROR",
                    "Failed to parse OpenAI response"));
            }

            return Result<LlmResponse>.Success(MapToLlmResponse(result, request.Model));
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "OpenAI request failed");
            return Result<LlmResponse>.Failure(new Error("NETWORK_ERROR", ex.Message));
        }
        catch (TaskCanceledException) when (ct.IsCancellationRequested)
        {
            return Result<LlmResponse>.Failure(new Error("CANCELLED", "Request was cancelled"));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error calling OpenAI");
            return Result<LlmResponse>.Failure(new Error("INTERNAL_ERROR", ex.Message));
        }
    }

    public async IAsyncEnumerable<Result<LlmStreamChunk>> StreamAsync(
        LlmRequest request,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        OpenAIRequest openAiRequest;
        HttpResponseMessage? response = null;
        Result<LlmStreamChunk>? errorResult = null;

        try
        {
            openAiRequest = MapToOpenAIRequest(request);
            openAiRequest.Stream = true;

            var httpRequest = new HttpRequestMessage(HttpMethod.Post, "chat/completions")
            {
                Content = new StringContent(
                    JsonSerializer.Serialize(openAiRequest, _jsonOptions),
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
                    "OPENAI_ERROR",
                    $"OpenAI API returned {response.StatusCode}: {error}"));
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

            if (!line.StartsWith("data: "))
                continue;

            var data = line[6..];

            if (data == "[DONE]")
                break;

            OpenAIStreamResponse? chunk;
            try
            {
                chunk = JsonSerializer.Deserialize<OpenAIStreamResponse>(data, _jsonOptions);
            }
            catch
            {
                continue;
            }

            if (chunk?.Choices?.FirstOrDefault()?.Delta is { } delta)
            {
                yield return Result<LlmStreamChunk>.Success(new LlmStreamChunk
                {
                    Content = delta.Content,
                    ToolCalls = MapToolCalls(delta.ToolCalls),
                    FinishReason = chunk.Choices[0].FinishReason,
                    Model = chunk.Model
                });
            }
        }
    }

    public async Task<Result<LlmEmbedding[]>> EmbedAsync(
        string[] texts,
        string? modelId = null,
        CancellationToken ct = default)
    {
        try
        {
            var modelName = modelId ?? "text-embedding-3-small";
            var request = new OpenAIEmbeddingBatchRequest
            {
                Model = modelName,
                Input = texts
            };

            var response = await _httpClient.PostAsJsonAsync(
                "embeddings",
                request,
                _jsonOptions,
                ct);

            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadAsStringAsync(ct);
                return Result<LlmEmbedding[]>.Failure(new Error(
                    "OPENAI_ERROR",
                    $"Embedding request failed: {error}"));
            }

            var result = await response.Content.ReadFromJsonAsync<OpenAIEmbeddingResponse>(_jsonOptions, ct);

            if (result?.Data is null || result.Data.Count == 0)
            {
                return Result<LlmEmbedding[]>.Failure(new Error(
                    "PARSE_ERROR",
                    "Failed to parse embedding response"));
            }

            var tokensPerEmbedding = (result.Usage?.TotalTokens ?? 0) / result.Data.Count;
            var embeddings = result.Data
                .OrderBy(d => d.Index)
                .Select(d => new LlmEmbedding
                {
                    Vector = d.Embedding,
                    Model = result.Model ?? modelName,
                    TokensUsed = tokensPerEmbedding
                })
                .ToArray();

            return Result<LlmEmbedding[]>.Success(embeddings);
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
            var response = await _httpClient.GetAsync("models", ct);
            return response.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    private OpenAIRequest MapToOpenAIRequest(LlmRequest request)
    {
        var messages = request.Messages.Select(m => new OpenAIMessage
        {
            Role = m.Role,
            Content = m.Content,
            ToolCalls = m.ToolCalls?.Select(tc => new OpenAIToolCall
            {
                Id = tc.Id,
                Type = "function",
                Function = new OpenAIFunctionCall
                {
                    Name = tc.Name,
                    Arguments = JsonSerializer.Serialize(tc.Arguments)
                }
            }).ToList(),
            ToolCallId = m.ToolCallId
        }).ToList();

        var tools = request.Tools?.Select(t => new OpenAITool
        {
            Type = "function",
            Function = new OpenAIFunctionDefinition
            {
                Name = t.Name,
                Description = t.Description,
                Parameters = t.Parameters
            }
        }).ToList();

        return new OpenAIRequest
        {
            Model = request.Model,
            Messages = messages,
            Tools = tools,
            Temperature = request.Temperature,
            MaxTokens = request.MaxTokens,
            TopP = request.TopP,
            Stop = request.Stop,
            ResponseFormat = request.JsonMode
                ? new OpenAIResponseFormat { Type = "json_object" }
                : null
        };
    }

    private LlmResponse MapToLlmResponse(OpenAIResponse response, string model)
    {
        var choice = response.Choices?.FirstOrDefault();

        return new LlmResponse
        {
            Content = choice?.Message?.Content,
            ToolCalls = MapToolCalls(choice?.Message?.ToolCalls),
            FinishReason = choice?.FinishReason,
            Model = response.Model ?? model,
            Usage = new LlmUsage
            {
                PromptTokens = response.Usage?.PromptTokens ?? 0,
                CompletionTokens = response.Usage?.CompletionTokens ?? 0,
                TotalTokens = response.Usage?.TotalTokens ?? 0
            }
        };
    }

    private IReadOnlyList<LlmToolCall>? MapToolCalls(IReadOnlyList<OpenAIToolCall>? toolCalls)
    {
        if (toolCalls is null || toolCalls.Count == 0)
            return null;

        return toolCalls.Select(tc => new LlmToolCall
        {
            Id = tc.Id ?? Guid.NewGuid().ToString(),
            Name = tc.Function?.Name ?? "",
            Arguments = tc.Function?.Arguments is { } args
                ? JsonSerializer.Deserialize<Dictionary<string, object>>(args) ?? new()
                : new()
        }).ToList();
    }

    public void Dispose()
    {
        _httpClient.Dispose();
    }
}

#region OpenAI Models

public sealed class OpenAIOptions
{
    public string? ApiKey { get; init; }
    public string? BaseUrl { get; init; }
    public string? Organization { get; init; }
    public IReadOnlyList<string> SupportedModels { get; init; } =
        ["gpt-4o", "gpt-4-turbo", "gpt-4", "gpt-3.5-turbo"];
}

public sealed class OpenAIRequest
{
    public required string Model { get; init; }
    public required List<OpenAIMessage> Messages { get; init; }
    public List<OpenAITool>? Tools { get; init; }
    public double? Temperature { get; init; }
    public int? MaxTokens { get; init; }
    public double? TopP { get; init; }
    public IReadOnlyList<string>? Stop { get; init; }
    public bool Stream { get; set; }
    public OpenAIResponseFormat? ResponseFormat { get; init; }
}

public sealed class OpenAIMessage
{
    public required string Role { get; init; }
    public string? Content { get; init; }
    public List<OpenAIToolCall>? ToolCalls { get; init; }
    public string? ToolCallId { get; init; }
}

public sealed class OpenAITool
{
    public required string Type { get; init; }
    public required OpenAIFunctionDefinition Function { get; init; }
}

public sealed class OpenAIFunctionDefinition
{
    public required string Name { get; init; }
    public string? Description { get; init; }
    public object? Parameters { get; init; }
}

public sealed class OpenAIToolCall
{
    public string? Id { get; init; }
    public string? Type { get; init; }
    public OpenAIFunctionCall? Function { get; init; }
}

public sealed class OpenAIFunctionCall
{
    public string? Name { get; init; }
    public string? Arguments { get; init; }
}

public sealed class OpenAIResponseFormat
{
    public required string Type { get; init; }
}

public sealed class OpenAIResponse
{
    public string? Id { get; init; }
    public string? Object { get; init; }
    public string? Model { get; init; }
    public List<OpenAIChoice>? Choices { get; init; }
    public OpenAIUsage? Usage { get; init; }
}

public sealed class OpenAIChoice
{
    public int Index { get; init; }
    public OpenAIMessage? Message { get; init; }
    public string? FinishReason { get; init; }
}

public sealed class OpenAIUsage
{
    public int PromptTokens { get; init; }
    public int CompletionTokens { get; init; }
    public int TotalTokens { get; init; }
}

public sealed class OpenAIStreamResponse
{
    public string? Id { get; init; }
    public string? Model { get; init; }
    public List<OpenAIStreamChoice>? Choices { get; init; }
}

public sealed class OpenAIStreamChoice
{
    public int Index { get; init; }
    public OpenAIStreamDelta? Delta { get; init; }
    public string? FinishReason { get; init; }
}

public sealed class OpenAIStreamDelta
{
    public string? Role { get; init; }
    public string? Content { get; init; }
    public List<OpenAIToolCall>? ToolCalls { get; init; }
}

public sealed class OpenAIEmbeddingRequest
{
    public required string Model { get; init; }
    public required string Input { get; init; }
}

public sealed class OpenAIEmbeddingBatchRequest
{
    public required string Model { get; init; }
    public required string[] Input { get; init; }
}

public sealed class OpenAIEmbeddingResponse
{
    public string? Object { get; init; }
    public string? Model { get; init; }
    public List<OpenAIEmbeddingData>? Data { get; init; }
    public OpenAIUsage? Usage { get; init; }
}

public sealed class OpenAIEmbeddingData
{
    public int Index { get; init; }
    public required float[] Embedding { get; init; }
}

#endregion
