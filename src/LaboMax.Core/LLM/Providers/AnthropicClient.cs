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
/// Anthropic Claude API client implementation supporting Claude 3 models.
/// </summary>
public sealed class AnthropicClient : ILlmClient, IDisposable
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<AnthropicClient> _logger;
    private readonly AnthropicOptions _options;
    private readonly JsonSerializerOptions _jsonOptions;

    private const string DefaultBaseUrl = "https://api.anthropic.com";
    private const string ApiVersion = "2023-06-01";

    public string ProviderId => "anthropic";
    public IReadOnlyList<string> SupportedModels => _options.SupportedModels;

    public AnthropicClient(
        HttpClient httpClient,
        ILogger<AnthropicClient> logger,
        IOptions<AnthropicOptions> options)
    {
        _httpClient = httpClient;
        _logger = logger;
        _options = options.Value;

        _httpClient.BaseAddress = new Uri(_options.BaseUrl ?? DefaultBaseUrl);
        _httpClient.DefaultRequestHeaders.Add("x-api-key", _options.ApiKey);
        _httpClient.DefaultRequestHeaders.Add("anthropic-version", ApiVersion);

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
            var claudeRequest = MapToClaudeRequest(request);

            var response = await _httpClient.PostAsJsonAsync(
                "/v1/messages",
                claudeRequest,
                _jsonOptions,
                ct);

            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadAsStringAsync(ct);
                _logger.LogError("Anthropic API error: {StatusCode} - {Error}",
                    response.StatusCode, error);

                return Result<LlmResponse>.Failure(new Error(
                    "ANTHROPIC_ERROR",
                    $"Anthropic API returned {response.StatusCode}: {error}"));
            }

            var result = await response.Content.ReadFromJsonAsync<ClaudeResponse>(_jsonOptions, ct);

            if (result is null)
            {
                return Result<LlmResponse>.Failure(new Error(
                    "PARSE_ERROR",
                    "Failed to parse Anthropic response"));
            }

            return Result<LlmResponse>.Success(MapToLlmResponse(result));
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "Anthropic request failed");
            return Result<LlmResponse>.Failure(new Error("NETWORK_ERROR", ex.Message));
        }
        catch (TaskCanceledException) when (ct.IsCancellationRequested)
        {
            return Result<LlmResponse>.Failure(new Error("CANCELLED", "Request was cancelled"));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error calling Anthropic");
            return Result<LlmResponse>.Failure(new Error("INTERNAL_ERROR", ex.Message));
        }
    }

    public async IAsyncEnumerable<Result<LlmStreamChunk>> StreamAsync(
        LlmRequest request,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ClaudeRequest claudeRequest;
        HttpResponseMessage? response = null;
        Result<LlmStreamChunk>? errorResult = null;

        try
        {
            claudeRequest = MapToClaudeRequest(request);
            claudeRequest.Stream = true;

            var httpRequest = new HttpRequestMessage(HttpMethod.Post, "/v1/messages")
            {
                Content = new StringContent(
                    JsonSerializer.Serialize(claudeRequest, _jsonOptions),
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
                    "ANTHROPIC_ERROR",
                    $"Anthropic API returned {response.StatusCode}: {error}"));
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

        string? currentEventType = null;
        var contentBuilder = new StringBuilder();
        var toolCalls = new List<LlmToolCall>();
        string? currentToolId = null;
        string? currentToolName = null;
        var currentToolArgs = new StringBuilder();

        while (!reader.EndOfStream && !ct.IsCancellationRequested)
        {
            var line = await reader.ReadLineAsync(ct);

            if (string.IsNullOrEmpty(line))
            {
                currentEventType = null;
                continue;
            }

            if (line.StartsWith("event: "))
            {
                currentEventType = line[7..];
                continue;
            }

            if (!line.StartsWith("data: "))
                continue;

            var data = line[6..];

            ClaudeStreamEvent? evt;
            try
            {
                evt = JsonSerializer.Deserialize<ClaudeStreamEvent>(data, _jsonOptions);
            }
            catch
            {
                continue;
            }

            if (evt is null) continue;

            switch (currentEventType)
            {
                case "content_block_delta":
                    if (evt.Delta?.Type == "text_delta")
                    {
                        yield return Result<LlmStreamChunk>.Success(new LlmStreamChunk
                        {
                            Content = evt.Delta.Text
                        });
                    }
                    else if (evt.Delta?.Type == "input_json_delta")
                    {
                        currentToolArgs.Append(evt.Delta.PartialJson);
                    }
                    break;

                case "content_block_start":
                    if (evt.ContentBlock is ClaudeToolUseBlock toolUseBlock)
                    {
                        currentToolId = toolUseBlock.Id;
                        currentToolName = toolUseBlock.Name;
                        currentToolArgs.Clear();
                    }
                    break;

                case "content_block_stop":
                    if (currentToolId is not null && currentToolName is not null)
                    {
                        Dictionary<string, object>? args = null;
                        var argsJson = currentToolArgs.ToString();
                        if (!string.IsNullOrEmpty(argsJson))
                        {
                            try
                            {
                                args = JsonSerializer.Deserialize<Dictionary<string, object>>(argsJson);
                            }
                            catch { }
                        }

                        yield return Result<LlmStreamChunk>.Success(new LlmStreamChunk
                        {
                            ToolCalls = [new LlmToolCall
                            {
                                Id = currentToolId,
                                Name = currentToolName,
                                Arguments = args ?? new()
                            }]
                        });

                        currentToolId = null;
                        currentToolName = null;
                    }
                    break;

                case "message_stop":
                    yield return Result<LlmStreamChunk>.Success(new LlmStreamChunk
                    {
                        FinishReason = "stop"
                    });
                    break;
            }
        }
    }

    public Task<Result<LlmEmbedding[]>> EmbedAsync(
        string[] texts,
        string? modelId = null,
        CancellationToken ct = default)
    {
        // Anthropic doesn't have a native embedding API
        return Task.FromResult(Result<LlmEmbedding[]>.Failure(new Error(
            "NOT_SUPPORTED",
            "Anthropic does not support embeddings")));
    }

    public async Task<bool> IsAvailableAsync(CancellationToken ct = default)
    {
        try
        {
            // Simple health check with minimal request
            var request = new ClaudeRequest
            {
                Model = "claude-3-haiku-20240307",
                MaxTokens = 1,
                Messages = [new ClaudeMessage { Role = "user", Content = "hi" }]
            };

            var response = await _httpClient.PostAsJsonAsync(
                "/v1/messages",
                request,
                _jsonOptions,
                ct);

            return response.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    private ClaudeRequest MapToClaudeRequest(LlmRequest request)
    {
        var messages = new List<ClaudeMessage>();
        string? systemPrompt = null;

        foreach (var msg in request.Messages)
        {
            if (msg.Role == "system")
            {
                systemPrompt = msg.Content;
                continue;
            }

            if (msg.Role == "tool")
            {
                messages.Add(new ClaudeMessage
                {
                    Role = "user",
                    Content = new List<ClaudeContentBlock>
                    {
                        new ClaudeToolResultBlock
                        {
                            Type = "tool_result",
                            ToolUseId = msg.ToolCallId ?? "",
                            Content = msg.Content ?? ""
                        }
                    }
                });
                continue;
            }

            var content = new List<ClaudeContentBlock>();

            if (!string.IsNullOrEmpty(msg.Content))
            {
                content.Add(new ClaudeTextBlock
                {
                    Type = "text",
                    Text = msg.Content
                });
            }

            if (msg.ToolCalls is { Count: > 0 })
            {
                foreach (var tc in msg.ToolCalls)
                {
                    content.Add(new ClaudeToolUseBlock
                    {
                        Type = "tool_use",
                        Id = tc.Id,
                        Name = tc.Name,
                        Input = tc.Arguments
                    });
                }
            }

            messages.Add(new ClaudeMessage
            {
                Role = msg.Role == "assistant" ? "assistant" : "user",
                Content = content.Count == 1 && content[0] is ClaudeTextBlock tb
                    ? tb.Text
                    : content
            });
        }

        var tools = request.Tools?.Select(t => new ClaudeTool
        {
            Name = t.Name,
            Description = t.Description,
            InputSchema = t.Parameters
        }).ToList();

        return new ClaudeRequest
        {
            Model = request.Model,
            Messages = messages,
            System = systemPrompt,
            Tools = tools,
            MaxTokens = request.MaxTokens ?? 4096,
            Temperature = request.Temperature,
            TopP = request.TopP,
            StopSequences = request.Stop?.ToList()
        };
    }

    private LlmResponse MapToLlmResponse(ClaudeResponse response)
    {
        var textContent = new StringBuilder();
        var toolCalls = new List<LlmToolCall>();

        foreach (var block in response.Content ?? [])
        {
            if (block.Type == "text")
            {
                textContent.Append(block.Text);
            }
            else if (block.Type == "tool_use")
            {
                toolCalls.Add(new LlmToolCall
                {
                    Id = block.Id ?? Guid.NewGuid().ToString(),
                    Name = block.Name ?? "",
                    Arguments = block.Input is JsonElement je
                        ? JsonSerializer.Deserialize<Dictionary<string, object>>(je.GetRawText()) ?? new()
                        : new()
                });
            }
        }

        return new LlmResponse
        {
            Content = textContent.Length > 0 ? textContent.ToString() : null,
            ToolCalls = toolCalls.Count > 0 ? toolCalls : null,
            FinishReason = response.StopReason,
            Model = response.Model ?? "",
            Usage = new LlmUsage
            {
                PromptTokens = response.Usage?.InputTokens ?? 0,
                CompletionTokens = response.Usage?.OutputTokens ?? 0,
                TotalTokens = (response.Usage?.InputTokens ?? 0) + (response.Usage?.OutputTokens ?? 0)
            }
        };
    }

    public void Dispose()
    {
        _httpClient.Dispose();
    }
}

#region Anthropic Models

public sealed class AnthropicOptions
{
    public string? ApiKey { get; init; }
    public string? BaseUrl { get; init; }
    public IReadOnlyList<string> SupportedModels { get; init; } =
        ["claude-3-opus-20240229", "claude-3-sonnet-20240229", "claude-3-haiku-20240307", "claude-3-5-sonnet-20241022"];
}

public sealed class ClaudeRequest
{
    public required string Model { get; init; }
    public required List<ClaudeMessage> Messages { get; init; }
    public string? System { get; init; }
    public List<ClaudeTool>? Tools { get; init; }
    public int MaxTokens { get; init; } = 4096;
    public double? Temperature { get; init; }
    public double? TopP { get; init; }
    public List<string>? StopSequences { get; init; }
    public bool Stream { get; set; }
}

public sealed class ClaudeMessage
{
    public required string Role { get; init; }
    public object? Content { get; init; }  // string or List<ClaudeContentBlock>
}

public abstract class ClaudeContentBlock
{
    public abstract string Type { get; init; }
}

public sealed class ClaudeTextBlock : ClaudeContentBlock
{
    public override string Type { get; init; } = "text";
    public required string Text { get; init; }
}

public sealed class ClaudeToolUseBlock : ClaudeContentBlock
{
    public override string Type { get; init; } = "tool_use";
    public required string Id { get; init; }
    public required string Name { get; init; }
    public Dictionary<string, object>? Input { get; init; }
}

public sealed class ClaudeToolResultBlock : ClaudeContentBlock
{
    public override string Type { get; init; } = "tool_result";
    public required string ToolUseId { get; init; }
    public required string Content { get; init; }
}

public sealed class ClaudeTool
{
    public required string Name { get; init; }
    public string? Description { get; init; }
    public object? InputSchema { get; init; }
}

public sealed class ClaudeResponse
{
    public string? Id { get; init; }
    public string? Type { get; init; }
    public string? Role { get; init; }
    public string? Model { get; init; }
    public List<ClaudeContentResponse>? Content { get; init; }
    public string? StopReason { get; init; }
    public ClaudeUsage? Usage { get; init; }
}

public sealed class ClaudeContentResponse
{
    public string Type { get; init; } = "";
    public string? Text { get; init; }
    public string? Id { get; init; }
    public string? Name { get; init; }
    public object? Input { get; init; }
}

public sealed class ClaudeUsage
{
    public int InputTokens { get; init; }
    public int OutputTokens { get; init; }
}

public sealed class ClaudeStreamEvent
{
    public string? Type { get; init; }
    public int? Index { get; init; }
    public ClaudeStreamDelta? Delta { get; init; }
    public ClaudeContentBlock? ContentBlock { get; init; }
    public ClaudeUsage? Usage { get; init; }
}

public sealed class ClaudeStreamDelta
{
    public string? Type { get; init; }
    public string? Text { get; init; }
    public string? PartialJson { get; init; }
}

#endregion
