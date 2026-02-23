using LaboMax.Shared;
using LaboMax.Shared.Interfaces;
using LaboMax.Shared.Models;
using Microsoft.Extensions.Logging;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LaboMax.Core.LLM;

/// <summary>
/// OpenAI-compatible provider implementation.
/// </summary>
public class OpenAiProvider : ILlmProvider
{
    private readonly LlmProviderOptions _providerOptions;
    private readonly ISecretsManager _secrets;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger _logger;
    private string? _apiKey;

    public LlmProviderConfig Config { get; }

    public OpenAiProvider(
        LlmProviderOptions options,
        ISecretsManager secrets,
        IHttpClientFactory httpClientFactory,
        ILogger logger)
    {
        _providerOptions = options;
        _secrets = secrets;
        _httpClientFactory = httpClientFactory;
        _logger = logger;

        Config = new LlmProviderConfig
        {
            ProviderId = "openai",
            DisplayName = "OpenAI",
            BaseUrl = options.BaseUrl ?? "https://api.openai.com/v1",
            Type = LlmProviderType.OpenAI,
            IsLocal = false,
            IsEnabled = options.Enabled,
            Priority = options.Priority,
            RateLimitPerMinute = options.RateLimitPerMinute,
            DefaultTimeoutMs = options.TimeoutMs
        };
    }

    public async Task<Result<Completion>> CompleteAsync(
        Prompt prompt,
        string modelId,
        CancellationToken ct)
    {
        var apiKey = await GetApiKeyAsync(ct).ConfigureAwait(false);
        if (apiKey is null)
        {
            return Error.Unauthorized("OpenAI API key not configured");
        }

        var client = _httpClientFactory.CreateClient();
        client.BaseAddress = new Uri(Config.BaseUrl);
        client.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey);
        client.Timeout = TimeSpan.FromMilliseconds(_providerOptions.TimeoutMs);

        var request = BuildChatRequest(prompt, modelId);

        try
        {
            var response = await client.PostAsJsonAsync(
                "/v1/chat/completions",
                request,
                ct).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                var errorContent = await response.Content.ReadAsStringAsync(ct);
                _logger.LogError("OpenAI API error: {StatusCode} - {Content}",
                    response.StatusCode, errorContent);

                return Error.ExternalService("OpenAI", $"API error: {response.StatusCode}",
                    (int)response.StatusCode);
            }

            var result = await response.Content
                .ReadFromJsonAsync<OpenAiChatResponse>(ct)
                .ConfigureAwait(false);

            if (result is null)
            {
                return Error.LlmError("openai", "Invalid response from API");
            }

            return ConvertToCompletion(result, modelId);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "OpenAI HTTP request failed");
            return Error.ExternalService("OpenAI", ex.Message);
        }
        catch (TaskCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (TaskCanceledException)
        {
            return Error.Timeout("OpenAI request timed out", _providerOptions.TimeoutMs);
        }
    }

    public async IAsyncEnumerable<Result<string>> StreamCompleteAsync(
        Prompt prompt,
        string modelId,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var apiKey = await GetApiKeyAsync(ct).ConfigureAwait(false);
        if (apiKey is null)
        {
            yield return Error.Unauthorized("OpenAI API key not configured");
            yield break;
        }

        var client = _httpClientFactory.CreateClient();
        client.BaseAddress = new Uri(Config.BaseUrl);
        client.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey);

        var request = BuildChatRequest(prompt, modelId);
        request.Stream = true;

        var httpRequest = new HttpRequestMessage(HttpMethod.Post, "/v1/chat/completions")
        {
            Content = JsonContent.Create(request)
        };

        using var response = await client.SendAsync(
            httpRequest,
            HttpCompletionOption.ResponseHeadersRead,
            ct).ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            yield return Error.ExternalService("OpenAI", $"API error: {response.StatusCode}");
            yield break;
        }

        using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var reader = new StreamReader(stream);

        while (!reader.EndOfStream && !ct.IsCancellationRequested)
        {
            var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            if (!line.StartsWith("data: "))
            {
                continue;
            }

            var data = line[6..];
            if (data == "[DONE]")
            {
                break;
            }

            var chunk = JsonSerializer.Deserialize<OpenAiStreamChunk>(data);
            var content = chunk?.Choices?.FirstOrDefault()?.Delta?.Content;

            if (!string.IsNullOrEmpty(content))
            {
                yield return content;
            }
        }
    }

    public async Task<Result<Embedding[]>> EmbedAsync(
        string[] texts,
        string modelId,
        CancellationToken ct)
    {
        var apiKey = await GetApiKeyAsync(ct).ConfigureAwait(false);
        if (apiKey is null)
        {
            return Error.Unauthorized("OpenAI API key not configured");
        }

        var client = _httpClientFactory.CreateClient();
        client.BaseAddress = new Uri(Config.BaseUrl);
        client.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey);

        var request = new
        {
            model = modelId,
            input = texts
        };

        var response = await client.PostAsJsonAsync("/v1/embeddings", request, ct)
            .ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            return Error.ExternalService("OpenAI", $"Embedding API error: {response.StatusCode}");
        }

        var result = await response.Content
            .ReadFromJsonAsync<OpenAiEmbeddingResponse>(ct)
            .ConfigureAwait(false);

        if (result?.Data is null)
        {
            return Error.LlmError("openai", "Invalid embedding response");
        }

        var embeddings = result.Data
            .OrderBy(d => d.Index)
            .Select((d, i) => new Embedding
            {
                Vector = d.Embedding,
                Text = texts[i],
                ModelId = modelId
            })
            .ToArray();

        return embeddings;
    }

    private async Task<string?> GetApiKeyAsync(CancellationToken ct)
    {
        if (_apiKey is not null)
        {
            return _apiKey;
        }

        if (_providerOptions.ApiKeySecret is null)
        {
            return null;
        }

        var result = await _secrets.GetSecretAsync(_providerOptions.ApiKeySecret, ct);
        if (result.IsSuccess)
        {
            _apiKey = result.Value;
        }

        return _apiKey;
    }

    private static OpenAiChatRequest BuildChatRequest(Prompt prompt, string modelId)
    {
        var messages = new List<OpenAiMessage>();

        if (prompt.SystemMessage is not null)
        {
            messages.Add(new OpenAiMessage { Role = "system", Content = prompt.SystemMessage });
        }

        foreach (var msg in prompt.Messages)
        {
            messages.Add(new OpenAiMessage
            {
                Role = msg.Role.ToString().ToLowerInvariant(),
                Content = msg.Content
            });
        }

        return new OpenAiChatRequest
        {
            Model = modelId,
            Messages = messages,
            Temperature = prompt.Temperature,
            MaxTokens = prompt.MaxTokens,
            Stop = prompt.StopSequences?.ToList()
        };
    }

    private Completion ConvertToCompletion(OpenAiChatResponse response, string modelId)
    {
        var choice = response.Choices?.FirstOrDefault();

        return new Completion
        {
            Content = choice?.Message?.Content ?? string.Empty,
            ModelId = response.Model ?? modelId,
            Provider = "openai",
            FinishReason = ConvertFinishReason(choice?.FinishReason),
            Usage = new TokenUsage
            {
                PromptTokens = response.Usage?.PromptTokens ?? 0,
                CompletionTokens = response.Usage?.CompletionTokens ?? 0
            },
            LatencyMs = 0  // Would be set by caller
        };
    }

    private static FinishReason ConvertFinishReason(string? reason)
    {
        return reason?.ToLowerInvariant() switch
        {
            "stop" => FinishReason.Stop,
            "length" => FinishReason.Length,
            "tool_calls" or "function_call" => FinishReason.ToolCalls,
            "content_filter" => FinishReason.ContentFilter,
            _ => FinishReason.Stop
        };
    }
}

/// <summary>
/// Anthropic Claude provider implementation.
/// </summary>
public class AnthropicProvider : ILlmProvider
{
    private readonly LlmProviderOptions _providerOptions;
    private readonly ISecretsManager _secrets;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger _logger;
    private string? _apiKey;

    public LlmProviderConfig Config { get; }

    public AnthropicProvider(
        LlmProviderOptions options,
        ISecretsManager secrets,
        IHttpClientFactory httpClientFactory,
        ILogger logger)
    {
        _providerOptions = options;
        _secrets = secrets;
        _httpClientFactory = httpClientFactory;
        _logger = logger;

        Config = new LlmProviderConfig
        {
            ProviderId = "anthropic",
            DisplayName = "Anthropic Claude",
            BaseUrl = options.BaseUrl ?? "https://api.anthropic.com",
            Type = LlmProviderType.Anthropic,
            IsLocal = false,
            IsEnabled = options.Enabled,
            Priority = options.Priority
        };
    }

    public async Task<Result<Completion>> CompleteAsync(
        Prompt prompt,
        string modelId,
        CancellationToken ct)
    {
        var apiKey = await GetApiKeyAsync(ct).ConfigureAwait(false);
        if (apiKey is null)
        {
            return Error.Unauthorized("Anthropic API key not configured");
        }

        var client = _httpClientFactory.CreateClient();
        client.BaseAddress = new Uri(Config.BaseUrl);
        client.DefaultRequestHeaders.Add("x-api-key", apiKey);
        client.DefaultRequestHeaders.Add("anthropic-version", "2023-06-01");

        var messages = prompt.Messages.Select(m => new
        {
            role = m.Role == ChatRole.User ? "user" : "assistant",
            content = m.Content
        }).ToList();

        var request = new
        {
            model = modelId,
            max_tokens = prompt.MaxTokens ?? 4096,
            system = prompt.SystemMessage,
            messages
        };

        try
        {
            var response = await client.PostAsJsonAsync("/v1/messages", request, ct)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                var errorContent = await response.Content.ReadAsStringAsync(ct);
                return Error.ExternalService("Anthropic", $"API error: {response.StatusCode}");
            }

            var result = await response.Content
                .ReadFromJsonAsync<AnthropicResponse>(ct)
                .ConfigureAwait(false);

            if (result is null)
            {
                return Error.LlmError("anthropic", "Invalid response from API");
            }

            return new Completion
            {
                Content = result.Content?.FirstOrDefault()?.Text ?? string.Empty,
                ModelId = result.Model ?? modelId,
                Provider = "anthropic",
                FinishReason = result.StopReason == "end_turn" ? FinishReason.Stop : FinishReason.Length,
                Usage = new TokenUsage
                {
                    PromptTokens = result.Usage?.InputTokens ?? 0,
                    CompletionTokens = result.Usage?.OutputTokens ?? 0
                }
            };
        }
        catch (HttpRequestException ex)
        {
            return Error.ExternalService("Anthropic", ex.Message);
        }
    }

    public async IAsyncEnumerable<Result<string>> StreamCompleteAsync(
        Prompt prompt,
        string modelId,
        [EnumeratorCancellation] CancellationToken ct)
    {
        // Simplified streaming implementation
        var result = await CompleteAsync(prompt, modelId, ct).ConfigureAwait(false);
        if (result.IsSuccess)
        {
            yield return result.Value.Content;
        }
        else
        {
            yield return result.Error;
        }
    }

    public Task<Result<Embedding[]>> EmbedAsync(string[] texts, string modelId, CancellationToken ct)
    {
        // Anthropic doesn't have a native embedding API
        return Task.FromResult<Result<Embedding[]>>(
            Error.NotFound("Anthropic does not support embeddings"));
    }

    private async Task<string?> GetApiKeyAsync(CancellationToken ct)
    {
        if (_apiKey is not null)
        {
            return _apiKey;
        }

        if (_providerOptions.ApiKeySecret is null)
        {
            return null;
        }

        var result = await _secrets.GetSecretAsync(_providerOptions.ApiKeySecret, ct);
        if (result.IsSuccess)
        {
            _apiKey = result.Value;
        }

        return _apiKey;
    }
}

/// <summary>
/// Ollama local provider implementation.
/// </summary>
public class OllamaProvider : ILlmProvider
{
    private readonly LlmProviderOptions _providerOptions;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger _logger;

    public LlmProviderConfig Config { get; }

    public OllamaProvider(
        LlmProviderOptions options,
        IHttpClientFactory httpClientFactory,
        ILogger logger)
    {
        _providerOptions = options;
        _httpClientFactory = httpClientFactory;
        _logger = logger;

        Config = new LlmProviderConfig
        {
            ProviderId = "ollama",
            DisplayName = "Ollama (Local)",
            BaseUrl = options.BaseUrl ?? "http://localhost:11434",
            Type = LlmProviderType.Ollama,
            IsLocal = true,
            IsEnabled = options.Enabled,
            Priority = options.Priority
        };
    }

    public async Task<Result<Completion>> CompleteAsync(
        Prompt prompt,
        string modelId,
        CancellationToken ct)
    {
        var client = _httpClientFactory.CreateClient();
        client.BaseAddress = new Uri(Config.BaseUrl);
        client.Timeout = TimeSpan.FromMilliseconds(_providerOptions.TimeoutMs);

        var messages = new List<object>();

        if (prompt.SystemMessage is not null)
        {
            messages.Add(new { role = "system", content = prompt.SystemMessage });
        }

        foreach (var msg in prompt.Messages)
        {
            messages.Add(new
            {
                role = msg.Role.ToString().ToLowerInvariant(),
                content = msg.Content
            });
        }

        var request = new
        {
            model = modelId,
            messages,
            stream = false,
            options = new
            {
                temperature = prompt.Temperature
            }
        };

        try
        {
            var response = await client.PostAsJsonAsync("/api/chat", request, ct)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                return Error.ExternalService("Ollama", $"API error: {response.StatusCode}");
            }

            var result = await response.Content
                .ReadFromJsonAsync<OllamaResponse>(ct)
                .ConfigureAwait(false);

            return new Completion
            {
                Content = result?.Message?.Content ?? string.Empty,
                ModelId = modelId,
                Provider = "ollama",
                FinishReason = FinishReason.Stop,
                Usage = new TokenUsage
                {
                    PromptTokens = result?.PromptEvalCount ?? 0,
                    CompletionTokens = result?.EvalCount ?? 0
                }
            };
        }
        catch (HttpRequestException ex)
        {
            return Error.ExternalService("Ollama", $"Connection failed: {ex.Message}");
        }
    }

    public async IAsyncEnumerable<Result<string>> StreamCompleteAsync(
        Prompt prompt,
        string modelId,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var result = await CompleteAsync(prompt, modelId, ct).ConfigureAwait(false);
        if (result.IsSuccess)
        {
            yield return result.Value.Content;
        }
        else
        {
            yield return result.Error;
        }
    }

    public Task<Result<Embedding[]>> EmbedAsync(string[] texts, string modelId, CancellationToken ct)
    {
        // Ollama embedding support would go here
        return Task.FromResult<Result<Embedding[]>>(
            Error.NotFound("Ollama embedding not implemented"));
    }
}

/// <summary>
/// Generic OpenAI-compatible provider for custom endpoints.
/// </summary>
public class GenericOpenAiProvider : OpenAiProvider
{
    public GenericOpenAiProvider(
        string providerId,
        LlmProviderOptions options,
        ISecretsManager secrets,
        IHttpClientFactory httpClientFactory,
        ILogger logger)
        : base(options, secrets, httpClientFactory, logger)
    {
    }
}

// Request/Response DTOs

internal class OpenAiChatRequest
{
    [JsonPropertyName("model")] public string? Model { get; set; }
    [JsonPropertyName("messages")] public List<OpenAiMessage>? Messages { get; set; }
    [JsonPropertyName("temperature")] public double Temperature { get; set; }
    [JsonPropertyName("max_tokens")] public int? MaxTokens { get; set; }
    [JsonPropertyName("stop")] public List<string>? Stop { get; set; }
    [JsonPropertyName("stream")] public bool Stream { get; set; }
}

internal class OpenAiMessage
{
    [JsonPropertyName("role")] public string? Role { get; set; }
    [JsonPropertyName("content")] public string? Content { get; set; }
}

internal class OpenAiChatResponse
{
    [JsonPropertyName("id")] public string? Id { get; set; }
    [JsonPropertyName("model")] public string? Model { get; set; }
    [JsonPropertyName("choices")] public List<OpenAiChoice>? Choices { get; set; }
    [JsonPropertyName("usage")] public OpenAiUsage? Usage { get; set; }
}

internal class OpenAiChoice
{
    [JsonPropertyName("message")] public OpenAiMessage? Message { get; set; }
    [JsonPropertyName("finish_reason")] public string? FinishReason { get; set; }
}

internal class OpenAiUsage
{
    [JsonPropertyName("prompt_tokens")] public int PromptTokens { get; set; }
    [JsonPropertyName("completion_tokens")] public int CompletionTokens { get; set; }
}

internal class OpenAiStreamChunk
{
    [JsonPropertyName("choices")] public List<StreamChoice>? Choices { get; set; }
}

internal class StreamChoice
{
    [JsonPropertyName("delta")] public StreamDelta? Delta { get; set; }
}

internal class StreamDelta
{
    [JsonPropertyName("content")] public string? Content { get; set; }
}

internal class OpenAiEmbeddingResponse
{
    [JsonPropertyName("data")] public List<EmbeddingData>? Data { get; set; }
}

internal class EmbeddingData
{
    [JsonPropertyName("index")] public int Index { get; set; }
    [JsonPropertyName("embedding")] public float[] Embedding { get; set; } = [];
}

internal class AnthropicResponse
{
    [JsonPropertyName("model")] public string? Model { get; set; }
    [JsonPropertyName("content")] public List<ContentBlock>? Content { get; set; }
    [JsonPropertyName("stop_reason")] public string? StopReason { get; set; }
    [JsonPropertyName("usage")] public AnthropicUsage? Usage { get; set; }
}

internal class ContentBlock
{
    [JsonPropertyName("type")] public string? Type { get; set; }
    [JsonPropertyName("text")] public string? Text { get; set; }
}

internal class AnthropicUsage
{
    [JsonPropertyName("input_tokens")] public int InputTokens { get; set; }
    [JsonPropertyName("output_tokens")] public int OutputTokens { get; set; }
}

internal class OllamaResponse
{
    [JsonPropertyName("message")] public OllamaMessage? Message { get; set; }
    [JsonPropertyName("prompt_eval_count")] public int PromptEvalCount { get; set; }
    [JsonPropertyName("eval_count")] public int EvalCount { get; set; }
}

internal class OllamaMessage
{
    [JsonPropertyName("content")] public string? Content { get; set; }
}
