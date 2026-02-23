using LaboMax.SDK;
using LaboMax.Shared;
using LaboMax.Shared.Models;
using Microsoft.Extensions.Logging;
using System.Net.Http.Headers;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace LaboMax.Plugins.Webhook;

/// <summary>
/// Webhook 플러그인 - HTTP 웹훅 송수신 지원.
/// Slack, Discord, Teams, GitHub, Stripe 등 다양한 서비스 연동.
/// </summary>
[SupportedOSPlatform("windows")]
[Plugin(
    Id = "labomax.webhook",
    Name = "Webhook Plugin",
    Description = "HTTP Webhook 송수신 - Slack, Discord, Teams, GitHub 등 연동",
    Version = "1.0.0",
    Author = "LaboMax Team")]
public sealed class WebhookPlugin : PluginBase, IDisposable
{
    private readonly ILogger<WebhookPlugin> _logger;
    private readonly HttpClient _httpClient;
    private readonly Dictionary<string, WebhookConfig> _registeredWebhooks = new();

    public WebhookPlugin(ILogger<WebhookPlugin> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _httpClient = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(30)
        };
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("LaboMax-Webhook/1.0");
    }

    public override Task<Result<Unit>> InitializeAsync(IPluginContext context, CancellationToken ct)
    {
        _logger.LogInformation("Webhook plugin initialized");
        return Task.FromResult(Result<Unit>.Success(Unit.Value));
    }

    #region Send Webhook Actions

    /// <summary>
    /// 일반 HTTP Webhook을 전송합니다.
    /// </summary>
    [Action(
        Name = "SendWebhook",
        Description = "HTTP POST 요청으로 Webhook을 전송합니다",
        Risk = RiskLevel.Medium)]
    public async Task<Result<WebhookResponse>> SendWebhookAsync(
        [ActionParam(Description = "Webhook URL", Required = true)] string url,
        [ActionParam(Description = "JSON 페이로드", Required = true)] string payload,
        [ActionParam(Description = "HTTP 메서드")] string method = "POST",
        [ActionParam(Description = "추가 헤더 (JSON 형식: {\"Header\":\"Value\"})")] string? headers = null,
        [ActionParam(Description = "타임아웃 (초)")] int timeoutSeconds = 30,
        CancellationToken ct = default)
    {
        try
        {
            _logger.LogInformation("Sending webhook to {Url}", url);

            using var request = new HttpRequestMessage(new HttpMethod(method.ToUpperInvariant()), url);
            request.Content = new StringContent(payload, Encoding.UTF8, "application/json");

            // 추가 헤더 설정
            if (!string.IsNullOrEmpty(headers))
            {
                var headerDict = JsonSerializer.Deserialize<Dictionary<string, string>>(headers);
                if (headerDict != null)
                {
                    foreach (var (key, value) in headerDict)
                    {
                        request.Headers.TryAddWithoutValidation(key, value);
                    }
                }
            }

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));

            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            using var response = await _httpClient.SendAsync(request, cts.Token);
            stopwatch.Stop();

            var responseBody = await response.Content.ReadAsStringAsync(ct);

            _logger.LogInformation("Webhook response: {StatusCode} in {Ms}ms",
                (int)response.StatusCode, stopwatch.ElapsedMilliseconds);

            return Result<WebhookResponse>.Success(new WebhookResponse(
                StatusCode: (int)response.StatusCode,
                Success: response.IsSuccessStatusCode,
                Body: responseBody,
                Headers: response.Headers.ToDictionary(h => h.Key, h => string.Join(", ", h.Value)),
                ElapsedMs: stopwatch.ElapsedMilliseconds
            ));
        }
        catch (TaskCanceledException)
        {
            return Error.Timeout("Webhook request timed out");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send webhook");
            return Error.External($"Webhook failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Slack Webhook을 전송합니다.
    /// </summary>
    [Action(
        Name = "SendSlackMessage",
        Description = "Slack Incoming Webhook으로 메시지를 전송합니다",
        Risk = RiskLevel.Medium)]
    public async Task<Result<WebhookResponse>> SendSlackMessageAsync(
        [ActionParam(Description = "Slack Webhook URL", Required = true)] string webhookUrl,
        [ActionParam(Description = "메시지 텍스트", Required = true)] string text,
        [ActionParam(Description = "채널 (#channel)")] string? channel = null,
        [ActionParam(Description = "봇 이름")] string? username = null,
        [ActionParam(Description = "아이콘 이모지 (:emoji:)")] string? iconEmoji = null,
        [ActionParam(Description = "첨부파일 (JSON 배열)")] string? attachments = null,
        [ActionParam(Description = "블록 (JSON 배열)")] string? blocks = null,
        CancellationToken ct = default)
    {
        try
        {
            var payload = new Dictionary<string, object> { ["text"] = text };

            if (!string.IsNullOrEmpty(channel)) payload["channel"] = channel;
            if (!string.IsNullOrEmpty(username)) payload["username"] = username;
            if (!string.IsNullOrEmpty(iconEmoji)) payload["icon_emoji"] = iconEmoji;

            if (!string.IsNullOrEmpty(attachments))
            {
                var attachList = JsonSerializer.Deserialize<JsonElement[]>(attachments);
                if (attachList != null) payload["attachments"] = attachList;
            }

            if (!string.IsNullOrEmpty(blocks))
            {
                var blockList = JsonSerializer.Deserialize<JsonElement[]>(blocks);
                if (blockList != null) payload["blocks"] = blockList;
            }

            var json = JsonSerializer.Serialize(payload);
            return await SendWebhookAsync(webhookUrl, json, ct: ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send Slack message");
            return Error.External($"Slack webhook failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Discord Webhook을 전송합니다.
    /// </summary>
    [Action(
        Name = "SendDiscordMessage",
        Description = "Discord Webhook으로 메시지를 전송합니다",
        Risk = RiskLevel.Medium)]
    public async Task<Result<WebhookResponse>> SendDiscordMessageAsync(
        [ActionParam(Description = "Discord Webhook URL", Required = true)] string webhookUrl,
        [ActionParam(Description = "메시지 내용", Required = true)] string content,
        [ActionParam(Description = "봇 이름")] string? username = null,
        [ActionParam(Description = "아바타 URL")] string? avatarUrl = null,
        [ActionParam(Description = "TTS 사용")] bool tts = false,
        [ActionParam(Description = "Embeds (JSON 배열)")] string? embeds = null,
        CancellationToken ct = default)
    {
        try
        {
            var payload = new Dictionary<string, object>
            {
                ["content"] = content,
                ["tts"] = tts
            };

            if (!string.IsNullOrEmpty(username)) payload["username"] = username;
            if (!string.IsNullOrEmpty(avatarUrl)) payload["avatar_url"] = avatarUrl;

            if (!string.IsNullOrEmpty(embeds))
            {
                var embedList = JsonSerializer.Deserialize<JsonElement[]>(embeds);
                if (embedList != null) payload["embeds"] = embedList;
            }

            var json = JsonSerializer.Serialize(payload);
            return await SendWebhookAsync(webhookUrl, json, ct: ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send Discord message");
            return Error.External($"Discord webhook failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Microsoft Teams Webhook을 전송합니다.
    /// </summary>
    [Action(
        Name = "SendTeamsMessage",
        Description = "Microsoft Teams Webhook으로 메시지를 전송합니다",
        Risk = RiskLevel.Medium)]
    public async Task<Result<WebhookResponse>> SendTeamsMessageAsync(
        [ActionParam(Description = "Teams Webhook URL", Required = true)] string webhookUrl,
        [ActionParam(Description = "메시지 텍스트", Required = true)] string text,
        [ActionParam(Description = "메시지 제목")] string? title = null,
        [ActionParam(Description = "테마 색상 (hex)")] string? themeColor = null,
        [ActionParam(Description = "액션 버튼 (JSON 배열: [{\"name\":\"...\",\"targets\":[{\"uri\":\"...\"}]}])")] string? potentialActions = null,
        CancellationToken ct = default)
    {
        try
        {
            var payload = new Dictionary<string, object>
            {
                ["@type"] = "MessageCard",
                ["@context"] = "http://schema.org/extensions",
                ["text"] = text
            };

            if (!string.IsNullOrEmpty(title)) payload["title"] = title;
            if (!string.IsNullOrEmpty(themeColor)) payload["themeColor"] = themeColor;

            if (!string.IsNullOrEmpty(potentialActions))
            {
                var actions = JsonSerializer.Deserialize<JsonElement[]>(potentialActions);
                if (actions != null) payload["potentialAction"] = actions;
            }

            var json = JsonSerializer.Serialize(payload);
            return await SendWebhookAsync(webhookUrl, json, ct: ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send Teams message");
            return Error.External($"Teams webhook failed: {ex.Message}");
        }
    }

    #endregion

    #region Signature Verification

    /// <summary>
    /// GitHub Webhook 서명을 검증합니다.
    /// </summary>
    [Action(
        Name = "VerifyGitHubSignature",
        Description = "GitHub Webhook의 X-Hub-Signature-256 헤더를 검증합니다",
        Risk = RiskLevel.Low)]
    public Task<Result<bool>> VerifyGitHubSignatureAsync(
        [ActionParam(Description = "요청 본문", Required = true)] string payload,
        [ActionParam(Description = "X-Hub-Signature-256 헤더 값", Required = true)] string signature,
        [ActionParam(Description = "Webhook Secret", Required = true)] string secret,
        CancellationToken ct = default)
    {
        try
        {
            if (!signature.StartsWith("sha256="))
                return Task.FromResult(Result<bool>.Success(false));

            var expectedSignature = signature[7..]; // Remove "sha256=" prefix
            var keyBytes = Encoding.UTF8.GetBytes(secret);
            var payloadBytes = Encoding.UTF8.GetBytes(payload);

            using var hmac = new HMACSHA256(keyBytes);
            var hash = hmac.ComputeHash(payloadBytes);
            var computedSignature = Convert.ToHexString(hash).ToLowerInvariant();

            var isValid = CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(expectedSignature),
                Encoding.UTF8.GetBytes(computedSignature));

            _logger.LogDebug("GitHub signature verification: {Result}", isValid);
            return Task.FromResult(Result<bool>.Success(isValid));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to verify GitHub signature");
            return Task.FromResult<Result<bool>>(Error.External($"Verification failed: {ex.Message}"));
        }
    }

    /// <summary>
    /// Stripe Webhook 서명을 검증합니다.
    /// </summary>
    [Action(
        Name = "VerifyStripeSignature",
        Description = "Stripe Webhook의 Stripe-Signature 헤더를 검증합니다",
        Risk = RiskLevel.Low)]
    public Task<Result<bool>> VerifyStripeSignatureAsync(
        [ActionParam(Description = "요청 본문", Required = true)] string payload,
        [ActionParam(Description = "Stripe-Signature 헤더 값", Required = true)] string signature,
        [ActionParam(Description = "Webhook Secret (whsec_...)", Required = true)] string secret,
        [ActionParam(Description = "허용 시간 오차 (초)")] int tolerance = 300,
        CancellationToken ct = default)
    {
        try
        {
            // Parse signature header: t=timestamp,v1=signature
            var parts = signature.Split(',')
                .Select(p => p.Split('='))
                .Where(p => p.Length == 2)
                .ToDictionary(p => p[0], p => p[1]);

            if (!parts.TryGetValue("t", out var timestamp) || !parts.TryGetValue("v1", out var expectedSig))
                return Task.FromResult(Result<bool>.Success(false));

            // Check timestamp
            if (long.TryParse(timestamp, out var ts))
            {
                var eventTime = DateTimeOffset.FromUnixTimeSeconds(ts);
                var age = DateTimeOffset.UtcNow - eventTime;
                if (Math.Abs(age.TotalSeconds) > tolerance)
                {
                    _logger.LogWarning("Stripe webhook timestamp too old: {Age}", age);
                    return Task.FromResult(Result<bool>.Success(false));
                }
            }

            // Compute expected signature
            var signedPayload = $"{timestamp}.{payload}";
            var keyBytes = Encoding.UTF8.GetBytes(secret);
            var payloadBytes = Encoding.UTF8.GetBytes(signedPayload);

            using var hmac = new HMACSHA256(keyBytes);
            var hash = hmac.ComputeHash(payloadBytes);
            var computedSig = Convert.ToHexString(hash).ToLowerInvariant();

            var isValid = CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(expectedSig),
                Encoding.UTF8.GetBytes(computedSig));

            _logger.LogDebug("Stripe signature verification: {Result}", isValid);
            return Task.FromResult(Result<bool>.Success(isValid));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to verify Stripe signature");
            return Task.FromResult<Result<bool>>(Error.External($"Verification failed: {ex.Message}"));
        }
    }

    #endregion

    #region Webhook Registration

    /// <summary>
    /// 웹훅 설정을 등록합니다.
    /// </summary>
    [Action(
        Name = "RegisterWebhook",
        Description = "재사용할 수 있는 Webhook 설정을 등록합니다",
        Risk = RiskLevel.Low)]
    public Task<Result<string>> RegisterWebhookAsync(
        [ActionParam(Description = "웹훅 이름", Required = true)] string name,
        [ActionParam(Description = "Webhook URL", Required = true)] string url,
        [ActionParam(Description = "서비스 타입 (generic, slack, discord, teams)")] string serviceType = "generic",
        [ActionParam(Description = "기본 헤더 (JSON)")] string? defaultHeaders = null,
        [ActionParam(Description = "서명 시크릿")] string? secret = null,
        CancellationToken ct = default)
    {
        try
        {
            var config = new WebhookConfig(
                Name: name,
                Url: url,
                ServiceType: serviceType,
                DefaultHeaders: string.IsNullOrEmpty(defaultHeaders)
                    ? new Dictionary<string, string>()
                    : JsonSerializer.Deserialize<Dictionary<string, string>>(defaultHeaders) ?? new(),
                Secret: secret,
                CreatedAt: DateTimeOffset.UtcNow
            );

            _registeredWebhooks[name] = config;
            _logger.LogInformation("Registered webhook '{Name}' ({Type})", name, serviceType);

            return Task.FromResult(Result<string>.Success(name));
        }
        catch (Exception ex)
        {
            return Task.FromResult<Result<string>>(Error.External($"Failed to register: {ex.Message}"));
        }
    }

    /// <summary>
    /// 등록된 웹훅으로 메시지를 전송합니다.
    /// </summary>
    [Action(
        Name = "SendToRegisteredWebhook",
        Description = "등록된 Webhook 설정을 사용하여 메시지를 전송합니다",
        Risk = RiskLevel.Medium)]
    public async Task<Result<WebhookResponse>> SendToRegisteredWebhookAsync(
        [ActionParam(Description = "등록된 웹훅 이름", Required = true)] string name,
        [ActionParam(Description = "메시지 또는 JSON 페이로드", Required = true)] string message,
        CancellationToken ct = default)
    {
        if (!_registeredWebhooks.TryGetValue(name, out var config))
            return Error.NotFound($"Webhook not registered: {name}");

        return config.ServiceType.ToLowerInvariant() switch
        {
            "slack" => await SendSlackMessageAsync(config.Url, message, ct: ct),
            "discord" => await SendDiscordMessageAsync(config.Url, message, ct: ct),
            "teams" => await SendTeamsMessageAsync(config.Url, text: message, ct: ct),
            _ => await SendWebhookAsync(config.Url, message,
                headers: config.DefaultHeaders.Count > 0 ? JsonSerializer.Serialize(config.DefaultHeaders) : null,
                ct: ct)
        };
    }

    /// <summary>
    /// 등록된 웹훅 목록을 가져옵니다.
    /// </summary>
    [Action(
        Name = "ListRegisteredWebhooks",
        Description = "등록된 모든 Webhook 설정 목록을 가져옵니다",
        Risk = RiskLevel.Low)]
    public Task<Result<WebhookConfig[]>> ListRegisteredWebhooksAsync(CancellationToken ct = default)
    {
        return Task.FromResult(Result<WebhookConfig[]>.Success(_registeredWebhooks.Values.ToArray()));
    }

    /// <summary>
    /// 등록된 웹훅을 삭제합니다.
    /// </summary>
    [Action(
        Name = "UnregisterWebhook",
        Description = "등록된 Webhook 설정을 삭제합니다",
        Risk = RiskLevel.Low)]
    public Task<Result<Unit>> UnregisterWebhookAsync(
        [ActionParam(Description = "웹훅 이름", Required = true)] string name,
        CancellationToken ct = default)
    {
        if (_registeredWebhooks.Remove(name))
        {
            _logger.LogInformation("Unregistered webhook '{Name}'", name);
            return Task.FromResult(Result<Unit>.Success(Unit.Value));
        }

        return Task.FromResult<Result<Unit>>(Error.NotFound($"Webhook not found: {name}"));
    }

    #endregion

    public override Task<Result<Unit>> ShutdownAsync(CancellationToken ct = default)
    {
        _logger.LogInformation("Webhook plugin shutting down");
        Dispose();
        return Task.FromResult(Result.Success());
    }

    public void Dispose()
    {
        _httpClient.Dispose();
    }
}

#region DTOs

public record WebhookResponse(
    int StatusCode,
    bool Success,
    string Body,
    Dictionary<string, string> Headers,
    long ElapsedMs
);

public record WebhookConfig(
    string Name,
    string Url,
    string ServiceType,
    Dictionary<string, string> DefaultHeaders,
    string? Secret,
    DateTimeOffset CreatedAt
);

#endregion
