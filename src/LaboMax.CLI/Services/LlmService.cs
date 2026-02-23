using System.Net.Http.Json;
using System.Text.Json;
using LaboMax.CLI.Infrastructure;

namespace LaboMax.CLI.Services;

/// <summary>
/// LLM 서비스 - Ollama 및 OpenAI/Anthropic 연동
/// </summary>
public sealed class LlmService : ILlmService, IDisposable
{
    private readonly HttpClient _httpClient;
    private readonly LlmOptions _options;

    public LlmService(LlmOptions options)
    {
        _options = options;
        _httpClient = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds)
        };
    }

    /// <summary>
    /// LLM에 프롬프트 전송
    /// </summary>
    public async Task<string> GenerateAsync(
        string prompt,
        string? systemPrompt = null,
        CancellationToken ct = default)
    {
        return _options.Provider.ToUpperInvariant() switch
        {
            "OLLAMA" => await GenerateWithOllamaAsync(prompt, systemPrompt, ct),
            "OPENAI" => await GenerateWithOpenAIAsync(prompt, systemPrompt, ct),
            "ANTHROPIC" => await GenerateWithAnthropicAsync(prompt, systemPrompt, ct),
            _ => throw new NotSupportedException($"지원하지 않는 LLM 프로바이더: {_options.Provider}")
        };
    }

    /// <summary>
    /// LLM 사용 가능 여부 확인
    /// </summary>
    public async Task<bool> IsAvailableAsync(CancellationToken ct = default)
    {
        try
        {
            if (string.Equals(_options.Provider, "ollama", StringComparison.OrdinalIgnoreCase))
            {
                var response = await _httpClient.GetAsync($"{_options.BaseUrl}/api/tags", ct);
                return response.IsSuccessStatusCode;
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    private async Task<string> GenerateWithOllamaAsync(
        string prompt,
        string? systemPrompt,
        CancellationToken ct)
    {
        var request = new
        {
            model = _options.Model,
            prompt = systemPrompt != null ? $"{systemPrompt}\n\n{prompt}" : prompt,
            stream = false
        };

        var response = await _httpClient.PostAsJsonAsync(
            $"{_options.BaseUrl}/api/generate",
            request,
            ct);

        response.EnsureSuccessStatusCode();

        var result = await response.Content.ReadFromJsonAsync<OllamaResponse>(ct);
        return result?.Response ?? string.Empty;
    }

    private async Task<string> GenerateWithOpenAIAsync(
        string prompt,
        string? systemPrompt,
        CancellationToken ct)
    {
        var apiKey = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
        if (string.IsNullOrEmpty(apiKey))
        {
            throw new InvalidOperationException("OPENAI_API_KEY 환경변수가 설정되지 않았습니다.");
        }

        var messages = new List<object>();
        if (systemPrompt != null)
        {
            messages.Add(new { role = "system", content = systemPrompt });
        }
        messages.Add(new { role = "user", content = prompt });

        var request = new
        {
            model = _options.Model,
            messages
        };

        var httpRequest = new HttpRequestMessage(HttpMethod.Post, $"{_options.BaseUrl}/chat/completions");
        httpRequest.Headers.Add("Authorization", $"Bearer {apiKey}");
        httpRequest.Content = JsonContent.Create(request);

        var response = await _httpClient.SendAsync(httpRequest, ct);
        response.EnsureSuccessStatusCode();

        var result = await response.Content.ReadFromJsonAsync<OpenAIResponse>(ct);
        return result?.Choices?.FirstOrDefault()?.Message?.Content ?? string.Empty;
    }

    private async Task<string> GenerateWithAnthropicAsync(
        string prompt,
        string? systemPrompt,
        CancellationToken ct)
    {
        var apiKey = Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY");
        if (string.IsNullOrEmpty(apiKey))
        {
            throw new InvalidOperationException("ANTHROPIC_API_KEY 환경변수가 설정되지 않았습니다.");
        }

        var request = new
        {
            model = _options.Model,
            max_tokens = 4096,
            system = systemPrompt,
            messages = new[]
            {
                new { role = "user", content = prompt }
            }
        };

        var httpRequest = new HttpRequestMessage(HttpMethod.Post, $"{_options.BaseUrl}/messages");
        httpRequest.Headers.Add("x-api-key", apiKey);
        httpRequest.Headers.Add("anthropic-version", "2023-06-01");
        httpRequest.Content = JsonContent.Create(request);

        var response = await _httpClient.SendAsync(httpRequest, ct);
        response.EnsureSuccessStatusCode();

        var result = await response.Content.ReadFromJsonAsync<AnthropicResponse>(ct);
        return result?.Content?.FirstOrDefault()?.Text ?? string.Empty;
    }

    /// <summary>
    /// 스트리밍 생성
    /// </summary>
    public async IAsyncEnumerable<string> StreamGenerateAsync(
        string prompt,
        string? systemPrompt = null,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        if (!string.Equals(_options.Provider, "ollama", StringComparison.OrdinalIgnoreCase))
        {
            // 비-Ollama는 전체 응답을 한 번에 반환
            var textResponse = await GenerateAsync(prompt, systemPrompt, ct);
            yield return textResponse;
            yield break;
        }

        // Ollama 스트리밍
        var streamRequest = new
        {
            model = _options.Model,
            prompt = systemPrompt != null ? $"{systemPrompt}\n\n{prompt}" : prompt,
            stream = true
        };

        var httpRequest = new HttpRequestMessage(HttpMethod.Post, $"{_options.BaseUrl}/api/generate");
        httpRequest.Content = JsonContent.Create(streamRequest);

        var httpResponse = await _httpClient.SendAsync(httpRequest, HttpCompletionOption.ResponseHeadersRead, ct);
        httpResponse.EnsureSuccessStatusCode();

        await using var stream = await httpResponse.Content.ReadAsStreamAsync(ct);
        using var reader = new StreamReader(stream);

        while (!reader.EndOfStream && !ct.IsCancellationRequested)
        {
            var line = await reader.ReadLineAsync(ct);
            if (string.IsNullOrEmpty(line)) continue;

            OllamaStreamResponse? chunk = null;
            var parseSuccess = false;

            try
            {
                chunk = JsonSerializer.Deserialize<OllamaStreamResponse>(line);
                parseSuccess = true;
            }
            catch
            {
                // 파싱 실패 시 건너뜀
            }

            if (parseSuccess && !string.IsNullOrEmpty(chunk?.Response))
            {
                yield return chunk.Response;
            }

            if (chunk?.Done == true) break;
        }
    }

    public void Dispose()
    {
        _httpClient.Dispose();
    }

    #region Response Models

    private sealed record OllamaResponse
    {
        public string? Response { get; init; }
    }

    private sealed record OllamaStreamResponse
    {
        public string? Response { get; init; }
        public bool Done { get; init; }
    }

    private sealed record OpenAIResponse
    {
        public List<OpenAIChoice>? Choices { get; init; }
    }

    private sealed record OpenAIChoice
    {
        public OpenAIMessage? Message { get; init; }
    }

    private sealed record OpenAIMessage
    {
        public string? Content { get; init; }
    }

    private sealed record AnthropicResponse
    {
        public List<AnthropicContent>? Content { get; init; }
    }

    private sealed record AnthropicContent
    {
        public string? Text { get; init; }
    }

    #endregion
}

/// <summary>
/// LLM 옵션
/// </summary>
public sealed record LlmOptions
{
    public string Provider { get; init; } = "ollama";
    public string BaseUrl { get; init; } = "http://localhost:11434";
    public string Model { get; init; } = "qwen2.5";
    public int TimeoutSeconds { get; init; } = 120;
}
