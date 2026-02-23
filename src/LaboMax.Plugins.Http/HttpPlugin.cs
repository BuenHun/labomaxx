using LaboMax.SDK;
using LaboMax.Shared;
using LaboMax.Shared.Models;
using Microsoft.Extensions.Logging;
using Polly;
using Polly.Retry;
using System.Net;
using System.Net.Http.Headers;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;

namespace LaboMax.Plugins.Http;

/// <summary>
/// HTTP/REST API 플러그인 - 외부 API 호출 자동화.
/// OpenClaw 스타일의 HTTP 클라이언트 기능 제공.
/// </summary>
[SupportedOSPlatform("windows")]
[Plugin(
    Id = "labomax.http",
    Name = "HTTP Plugin",
    Description = "HTTP/REST API 호출 - GET, POST, PUT, DELETE 등",
    Version = "1.0.0",
    Author = "LaboMax Team")]
public sealed class HttpPlugin : PluginBase, IDisposable
{
    private readonly ILogger<HttpPlugin> _logger;
    private readonly HttpClient _httpClient;
    private readonly ResiliencePipeline<HttpResponseMessage> _resiliencePipeline;
    private readonly Dictionary<string, string> _defaultHeaders = new();
    private readonly Dictionary<string, HttpClientConfig> _savedConfigs = new();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    public HttpPlugin(ILogger<HttpPlugin> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        var handler = new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.All
        };

        _httpClient = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(30)
        };

        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("LaboMax-Http/1.0");

        // Polly 리트라이 정책
        _resiliencePipeline = new ResiliencePipelineBuilder<HttpResponseMessage>()
            .AddRetry(new RetryStrategyOptions<HttpResponseMessage>
            {
                ShouldHandle = new PredicateBuilder<HttpResponseMessage>()
                    .Handle<HttpRequestException>()
                    .HandleResult(r => r.StatusCode >= HttpStatusCode.InternalServerError),
                MaxRetryAttempts = 3,
                Delay = TimeSpan.FromSeconds(1),
                BackoffType = DelayBackoffType.Exponential
            })
            .Build();
    }

    public override Task<Result<Unit>> InitializeAsync(IPluginContext context, CancellationToken ct)
    {
        _logger.LogInformation("HTTP plugin initialized");
        return Task.FromResult(Result<Unit>.Success(Unit.Value));
    }

    #region Basic HTTP Methods

    /// <summary>
    /// GET 요청을 보냅니다.
    /// </summary>
    [Action(
        Name = "Get",
        Description = "HTTP GET 요청을 보냅니다",
        Risk = RiskLevel.Low)]
    public async Task<Result<HttpResponse>> GetAsync(
        [ActionParam(Description = "URL", Required = true)] string url,
        [ActionParam(Description = "헤더 (JSON)")] string? headers = null,
        [ActionParam(Description = "쿼리 파라미터 (JSON)")] string? queryParams = null,
        [ActionParam(Description = "타임아웃 (초)")] int timeoutSeconds = 30,
        [ActionParam(Description = "리트라이 사용")] bool useRetry = true,
        CancellationToken ct = default)
    {
        return await SendRequestAsync(HttpMethod.Get, url, null, headers, queryParams, timeoutSeconds, useRetry, ct);
    }

    /// <summary>
    /// POST 요청을 보냅니다.
    /// </summary>
    [Action(
        Name = "Post",
        Description = "HTTP POST 요청을 보냅니다",
        Risk = RiskLevel.Medium)]
    public async Task<Result<HttpResponse>> PostAsync(
        [ActionParam(Description = "URL", Required = true)] string url,
        [ActionParam(Description = "요청 본문 (JSON)", Required = true)] string body,
        [ActionParam(Description = "헤더 (JSON)")] string? headers = null,
        [ActionParam(Description = "Content-Type")] string contentType = "application/json",
        [ActionParam(Description = "타임아웃 (초)")] int timeoutSeconds = 30,
        CancellationToken ct = default)
    {
        return await SendRequestAsync(HttpMethod.Post, url, body, headers, null, timeoutSeconds, true, ct, contentType);
    }

    /// <summary>
    /// PUT 요청을 보냅니다.
    /// </summary>
    [Action(
        Name = "Put",
        Description = "HTTP PUT 요청을 보냅니다",
        Risk = RiskLevel.Medium)]
    public async Task<Result<HttpResponse>> PutAsync(
        [ActionParam(Description = "URL", Required = true)] string url,
        [ActionParam(Description = "요청 본문 (JSON)", Required = true)] string body,
        [ActionParam(Description = "헤더 (JSON)")] string? headers = null,
        [ActionParam(Description = "Content-Type")] string contentType = "application/json",
        [ActionParam(Description = "타임아웃 (초)")] int timeoutSeconds = 30,
        CancellationToken ct = default)
    {
        return await SendRequestAsync(HttpMethod.Put, url, body, headers, null, timeoutSeconds, true, ct, contentType);
    }

    /// <summary>
    /// PATCH 요청을 보냅니다.
    /// </summary>
    [Action(
        Name = "Patch",
        Description = "HTTP PATCH 요청을 보냅니다",
        Risk = RiskLevel.Medium)]
    public async Task<Result<HttpResponse>> PatchAsync(
        [ActionParam(Description = "URL", Required = true)] string url,
        [ActionParam(Description = "요청 본문 (JSON)", Required = true)] string body,
        [ActionParam(Description = "헤더 (JSON)")] string? headers = null,
        [ActionParam(Description = "타임아웃 (초)")] int timeoutSeconds = 30,
        CancellationToken ct = default)
    {
        return await SendRequestAsync(HttpMethod.Patch, url, body, headers, null, timeoutSeconds, true, ct);
    }

    /// <summary>
    /// DELETE 요청을 보냅니다.
    /// </summary>
    [Action(
        Name = "Delete",
        Description = "HTTP DELETE 요청을 보냅니다",
        Risk = RiskLevel.High)]
    public async Task<Result<HttpResponse>> DeleteAsync(
        [ActionParam(Description = "URL", Required = true)] string url,
        [ActionParam(Description = "헤더 (JSON)")] string? headers = null,
        [ActionParam(Description = "타임아웃 (초)")] int timeoutSeconds = 30,
        CancellationToken ct = default)
    {
        return await SendRequestAsync(HttpMethod.Delete, url, null, headers, null, timeoutSeconds, true, ct);
    }

    /// <summary>
    /// HEAD 요청을 보냅니다.
    /// </summary>
    [Action(
        Name = "Head",
        Description = "HTTP HEAD 요청을 보냅니다 (헤더만 반환)",
        Risk = RiskLevel.Low)]
    public async Task<Result<HttpResponse>> HeadAsync(
        [ActionParam(Description = "URL", Required = true)] string url,
        [ActionParam(Description = "헤더 (JSON)")] string? headers = null,
        [ActionParam(Description = "타임아웃 (초)")] int timeoutSeconds = 30,
        CancellationToken ct = default)
    {
        return await SendRequestAsync(HttpMethod.Head, url, null, headers, null, timeoutSeconds, false, ct);
    }

    #endregion

    #region Advanced Features

    /// <summary>
    /// 파일을 다운로드합니다.
    /// </summary>
    [Action(
        Name = "DownloadFile",
        Description = "URL에서 파일을 다운로드합니다",
        Risk = RiskLevel.Medium)]
    public async Task<Result<DownloadResult>> DownloadFileAsync(
        [ActionParam(Description = "URL", Required = true)] string url,
        [ActionParam(Description = "저장 경로", Required = true)] string savePath,
        [ActionParam(Description = "헤더 (JSON)")] string? headers = null,
        [ActionParam(Description = "진행률 콜백")] bool reportProgress = false,
        CancellationToken ct = default)
    {
        try
        {
            _logger.LogInformation("Downloading from {Url} to {Path}", url, savePath);

            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            ApplyHeaders(request, headers);

            using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();

            var totalBytes = response.Content.Headers.ContentLength ?? -1L;
            var contentType = response.Content.Headers.ContentType?.MediaType ?? "application/octet-stream";

            // 디렉토리 생성
            var dir = Path.GetDirectoryName(savePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            await using var contentStream = await response.Content.ReadAsStreamAsync(ct);
            await using var fileStream = new FileStream(savePath, FileMode.Create, FileAccess.Write, FileShare.None, 8192, true);

            var buffer = new byte[8192];
            var totalRead = 0L;
            int read;

            while ((read = await contentStream.ReadAsync(buffer, ct)) > 0)
            {
                await fileStream.WriteAsync(buffer.AsMemory(0, read), ct);
                totalRead += read;
            }

            _logger.LogInformation("Downloaded {Bytes} bytes to {Path}", totalRead, savePath);

            return Result<DownloadResult>.Success(new DownloadResult(
                FilePath: savePath,
                FileSize: totalRead,
                ContentType: contentType,
                FileName: Path.GetFileName(savePath)
            ));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Download failed");
            return Error.External($"Download failed: {ex.Message}");
        }
    }

    /// <summary>
    /// 파일을 업로드합니다.
    /// </summary>
    [Action(
        Name = "UploadFile",
        Description = "파일을 URL에 업로드합니다 (multipart/form-data)",
        Risk = RiskLevel.Medium)]
    public async Task<Result<HttpResponse>> UploadFileAsync(
        [ActionParam(Description = "URL", Required = true)] string url,
        [ActionParam(Description = "파일 경로", Required = true)] string filePath,
        [ActionParam(Description = "폼 필드 이름")] string fieldName = "file",
        [ActionParam(Description = "추가 폼 데이터 (JSON)")] string? formData = null,
        [ActionParam(Description = "헤더 (JSON)")] string? headers = null,
        CancellationToken ct = default)
    {
        try
        {
            if (!File.Exists(filePath))
                return Error.NotFound($"File not found: {filePath}");

            _logger.LogInformation("Uploading {File} to {Url}", filePath, url);

            using var content = new MultipartFormDataContent();

            // 파일 추가
            var fileBytes = await File.ReadAllBytesAsync(filePath, ct);
            var fileContent = new ByteArrayContent(fileBytes);
            fileContent.Headers.ContentType = MediaTypeHeaderValue.Parse("application/octet-stream");
            content.Add(fileContent, fieldName, Path.GetFileName(filePath));

            // 추가 폼 데이터
            if (!string.IsNullOrEmpty(formData))
            {
                var formDict = JsonSerializer.Deserialize<Dictionary<string, string>>(formData);
                if (formDict != null)
                {
                    foreach (var (key, value) in formDict)
                    {
                        content.Add(new StringContent(value), key);
                    }
                }
            }

            using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = content };
            ApplyHeaders(request, headers);

            var response = await _httpClient.SendAsync(request, ct);
            return await CreateHttpResponseAsync(response, ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Upload failed");
            return Error.External($"Upload failed: {ex.Message}");
        }
    }

    /// <summary>
    /// GraphQL 쿼리를 실행합니다.
    /// </summary>
    [Action(
        Name = "GraphQL",
        Description = "GraphQL 쿼리를 실행합니다",
        Risk = RiskLevel.Medium)]
    public async Task<Result<HttpResponse>> GraphQLAsync(
        [ActionParam(Description = "GraphQL 엔드포인트", Required = true)] string url,
        [ActionParam(Description = "쿼리", Required = true)] string query,
        [ActionParam(Description = "변수 (JSON)")] string? variables = null,
        [ActionParam(Description = "작업 이름")] string? operationName = null,
        [ActionParam(Description = "헤더 (JSON)")] string? headers = null,
        CancellationToken ct = default)
    {
        var payload = new Dictionary<string, object?> { ["query"] = query };

        if (!string.IsNullOrEmpty(variables))
        {
            var varsObj = JsonSerializer.Deserialize<JsonElement>(variables);
            payload["variables"] = varsObj;
        }

        if (!string.IsNullOrEmpty(operationName))
            payload["operationName"] = operationName;

        var body = JsonSerializer.Serialize(payload, JsonOptions);
        return await PostAsync(url, body, headers, ct: ct);
    }

    /// <summary>
    /// 여러 요청을 병렬로 실행합니다.
    /// </summary>
    [Action(
        Name = "ParallelRequests",
        Description = "여러 HTTP 요청을 병렬로 실행합니다",
        Risk = RiskLevel.Medium)]
    public async Task<Result<List<HttpResponse>>> ParallelRequestsAsync(
        [ActionParam(Description = "요청 목록 (JSON 배열)", Required = true)] string requests,
        [ActionParam(Description = "최대 동시 요청 수")] int maxConcurrency = 5,
        CancellationToken ct = default)
    {
        try
        {
            var requestList = JsonSerializer.Deserialize<List<ParallelRequest>>(requests, JsonOptions);
            if (requestList == null || requestList.Count == 0)
                return Error.Validation("Invalid requests JSON");

            _logger.LogInformation("Executing {Count} parallel requests", requestList.Count);

            using var semaphore = new SemaphoreSlim(maxConcurrency);
            var tasks = requestList.Select(async req =>
            {
                await semaphore.WaitAsync(ct);
                try
                {
                    var method = new HttpMethod(req.Method.ToUpperInvariant());
                    var result = await SendRequestAsync(method, req.Url, req.Body, req.Headers, null, 30, true, ct);
                    return result.IsSuccess ? result.Value : new HttpResponse(0, "", new(), null, false, result.Error.Message);
                }
                finally
                {
                    semaphore.Release();
                }
            });

            var results = await Task.WhenAll(tasks);
            return Result<List<HttpResponse>>.Success(results.ToList());
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Parallel requests failed");
            return Error.External($"Parallel requests failed: {ex.Message}");
        }
    }

    #endregion

    #region Configuration

    /// <summary>
    /// 기본 헤더를 설정합니다.
    /// </summary>
    [Action(
        Name = "SetDefaultHeaders",
        Description = "모든 요청에 적용될 기본 헤더를 설정합니다",
        Risk = RiskLevel.Low)]
    public Task<Result<Unit>> SetDefaultHeadersAsync(
        [ActionParam(Description = "헤더 (JSON)", Required = true)] string headers,
        CancellationToken ct = default)
    {
        try
        {
            var headerDict = JsonSerializer.Deserialize<Dictionary<string, string>>(headers);
            if (headerDict == null)
                return Task.FromResult<Result<Unit>>(Error.Validation("Invalid headers JSON"));

            _defaultHeaders.Clear();
            foreach (var (key, value) in headerDict)
            {
                _defaultHeaders[key] = value;
            }

            _logger.LogInformation("Set {Count} default headers", _defaultHeaders.Count);
            return Task.FromResult(Result<Unit>.Success(Unit.Value));
        }
        catch (Exception ex)
        {
            return Task.FromResult<Result<Unit>>(Error.External($"Failed to set headers: {ex.Message}"));
        }
    }

    /// <summary>
    /// Bearer 토큰을 설정합니다.
    /// </summary>
    [Action(
        Name = "SetBearerToken",
        Description = "Authorization Bearer 토큰을 설정합니다",
        Risk = RiskLevel.Low)]
    public Task<Result<Unit>> SetBearerTokenAsync(
        [ActionParam(Description = "토큰", Required = true)] string token,
        CancellationToken ct = default)
    {
        _defaultHeaders["Authorization"] = $"Bearer {token}";
        _logger.LogInformation("Bearer token set");
        return Task.FromResult(Result<Unit>.Success(Unit.Value));
    }

    /// <summary>
    /// Basic 인증을 설정합니다.
    /// </summary>
    [Action(
        Name = "SetBasicAuth",
        Description = "Basic 인증을 설정합니다",
        Risk = RiskLevel.Low)]
    public Task<Result<Unit>> SetBasicAuthAsync(
        [ActionParam(Description = "사용자 이름", Required = true)] string username,
        [ActionParam(Description = "비밀번호", Required = true)] string password,
        CancellationToken ct = default)
    {
        var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{username}:{password}"));
        _defaultHeaders["Authorization"] = $"Basic {credentials}";
        _logger.LogInformation("Basic auth set for user {User}", username);
        return Task.FromResult(Result<Unit>.Success(Unit.Value));
    }

    /// <summary>
    /// API 클라이언트 설정을 저장합니다.
    /// </summary>
    [Action(
        Name = "SaveConfig",
        Description = "재사용할 수 있는 API 클라이언트 설정을 저장합니다",
        Risk = RiskLevel.Low)]
    public Task<Result<Unit>> SaveConfigAsync(
        [ActionParam(Description = "설정 이름", Required = true)] string name,
        [ActionParam(Description = "Base URL", Required = true)] string baseUrl,
        [ActionParam(Description = "헤더 (JSON)")] string? headers = null,
        [ActionParam(Description = "타임아웃 (초)")] int timeoutSeconds = 30,
        CancellationToken ct = default)
    {
        var config = new HttpClientConfig(
            Name: name,
            BaseUrl: baseUrl.TrimEnd('/'),
            Headers: string.IsNullOrEmpty(headers)
                ? new Dictionary<string, string>()
                : JsonSerializer.Deserialize<Dictionary<string, string>>(headers) ?? new(),
            TimeoutSeconds: timeoutSeconds
        );

        _savedConfigs[name] = config;
        _logger.LogInformation("Saved HTTP config '{Name}'", name);

        return Task.FromResult(Result<Unit>.Success(Unit.Value));
    }

    /// <summary>
    /// 저장된 설정으로 요청을 보냅니다.
    /// </summary>
    [Action(
        Name = "RequestWithConfig",
        Description = "저장된 설정을 사용하여 요청을 보냅니다",
        Risk = RiskLevel.Medium)]
    public async Task<Result<HttpResponse>> RequestWithConfigAsync(
        [ActionParam(Description = "설정 이름", Required = true)] string configName,
        [ActionParam(Description = "HTTP 메서드")] string method = "GET",
        [ActionParam(Description = "경로")] string path = "",
        [ActionParam(Description = "요청 본문")] string? body = null,
        [ActionParam(Description = "추가 헤더 (JSON)")] string? headers = null,
        CancellationToken ct = default)
    {
        if (!_savedConfigs.TryGetValue(configName, out var config))
            return Error.NotFound($"Config not found: {configName}");

        var url = $"{config.BaseUrl}/{path.TrimStart('/')}";

        // 설정의 헤더 + 추가 헤더 병합
        var mergedHeaders = new Dictionary<string, string>(config.Headers);
        if (!string.IsNullOrEmpty(headers))
        {
            var additionalHeaders = JsonSerializer.Deserialize<Dictionary<string, string>>(headers);
            if (additionalHeaders != null)
            {
                foreach (var (key, value) in additionalHeaders)
                {
                    mergedHeaders[key] = value;
                }
            }
        }

        var headersJson = mergedHeaders.Count > 0 ? JsonSerializer.Serialize(mergedHeaders) : null;

        return await SendRequestAsync(
            new HttpMethod(method.ToUpperInvariant()),
            url,
            body,
            headersJson,
            null,
            config.TimeoutSeconds,
            true,
            ct);
    }

    #endregion

    #region Helper Methods

    private async Task<Result<HttpResponse>> SendRequestAsync(
        HttpMethod method,
        string url,
        string? body,
        string? headers,
        string? queryParams,
        int timeoutSeconds,
        bool useRetry,
        CancellationToken ct,
        string contentType = "application/json")
    {
        try
        {
            // 쿼리 파라미터 추가
            if (!string.IsNullOrEmpty(queryParams))
            {
                var queryDict = JsonSerializer.Deserialize<Dictionary<string, string>>(queryParams);
                if (queryDict != null && queryDict.Count > 0)
                {
                    var query = string.Join("&", queryDict.Select(p => $"{Uri.EscapeDataString(p.Key)}={Uri.EscapeDataString(p.Value)}"));
                    url = url.Contains('?') ? $"{url}&{query}" : $"{url}?{query}";
                }
            }

            _logger.LogDebug("{Method} {Url}", method, url);

            using var request = new HttpRequestMessage(method, url);

            // 헤더 적용
            ApplyHeaders(request, headers);

            // 본문 적용
            if (!string.IsNullOrEmpty(body))
            {
                request.Content = new StringContent(body, Encoding.UTF8, contentType);
            }

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));

            var stopwatch = System.Diagnostics.Stopwatch.StartNew();

            HttpResponseMessage response;
            if (useRetry)
            {
                response = await _resiliencePipeline.ExecuteAsync(
                    async token => await _httpClient.SendAsync(request, token),
                    cts.Token);
            }
            else
            {
                response = await _httpClient.SendAsync(request, cts.Token);
            }

            stopwatch.Stop();

            return await CreateHttpResponseAsync(response, ct, stopwatch.ElapsedMilliseconds);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return Error.Timeout($"Request timed out after {timeoutSeconds} seconds");
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "HTTP request failed");
            return Error.External($"Request failed: {ex.Message}");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error");
            return Error.External($"Request failed: {ex.Message}");
        }
    }

    private void ApplyHeaders(HttpRequestMessage request, string? headers)
    {
        // 기본 헤더 적용
        foreach (var (key, value) in _defaultHeaders)
        {
            request.Headers.TryAddWithoutValidation(key, value);
        }

        // 추가 헤더 적용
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
    }

    private static async Task<Result<HttpResponse>> CreateHttpResponseAsync(
        HttpResponseMessage response,
        CancellationToken ct,
        long elapsedMs = 0)
    {
        var body = await response.Content.ReadAsStringAsync(ct);
        var headers = response.Headers.ToDictionary(
            h => h.Key,
            h => string.Join(", ", h.Value));

        // Content 헤더도 추가
        foreach (var header in response.Content.Headers)
        {
            headers[header.Key] = string.Join(", ", header.Value);
        }

        return Result<HttpResponse>.Success(new HttpResponse(
            StatusCode: (int)response.StatusCode,
            Body: body,
            Headers: headers,
            ContentType: response.Content.Headers.ContentType?.MediaType,
            IsSuccess: response.IsSuccessStatusCode,
            Error: response.IsSuccessStatusCode ? null : response.ReasonPhrase,
            ElapsedMs: elapsedMs
        ));
    }

    #endregion

    public override Task<Result<Unit>> ShutdownAsync(CancellationToken ct = default)
    {
        _logger.LogInformation("HTTP plugin shutting down");
        Dispose();
        return Task.FromResult(Result.Success());
    }

    public void Dispose()
    {
        _httpClient.Dispose();
    }
}

#region DTOs

public record HttpResponse(
    int StatusCode,
    string Body,
    Dictionary<string, string> Headers,
    string? ContentType,
    bool IsSuccess,
    string? Error = null,
    long ElapsedMs = 0
);

public record DownloadResult(
    string FilePath,
    long FileSize,
    string ContentType,
    string FileName
);

public record ParallelRequest(
    string Method,
    string Url,
    string? Body,
    string? Headers
);

public record HttpClientConfig(
    string Name,
    string BaseUrl,
    Dictionary<string, string> Headers,
    int TimeoutSeconds
);

#endregion
