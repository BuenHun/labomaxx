using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LaboMax.CLI.Services;

/// <summary>
/// Core 서버 HTTP 클라이언트.
/// CLI에서 실제 Core API를 호출합니다.
/// </summary>
public sealed class CoreClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly string _baseUrl;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public CoreClient(string baseUrl = "http://localhost:5000")
    {
        _baseUrl = baseUrl.TrimEnd('/');
        _http = new HttpClient
        {
            BaseAddress = new Uri(_baseUrl),
            Timeout = TimeSpan.FromMinutes(10)
        };
    }

    /// <summary>
    /// Core 서버 헬스 체크
    /// </summary>
    public async Task<bool> IsHealthyAsync(CancellationToken ct = default)
    {
        try
        {
            var response = await _http.GetAsync("/health", ct);
            return response.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 작업 생성 및 실행
    /// </summary>
    public async Task<JobResponse?> CreateJobAsync(string goal, JobOptions? options = null, CancellationToken ct = default)
    {
        var request = new CreateJobRequest
        {
            Goal = new GoalRequest { Description = goal },
            Options = options ?? new JobOptions()
        };

        var response = await _http.PostAsJsonAsync("/api/v1/jobs", request, JsonOptions, ct);

        if (!response.IsSuccessStatusCode)
        {
            var error = await response.Content.ReadAsStringAsync(ct);
            throw new CoreApiException($"Job creation failed: {error}");
        }

        return await response.Content.ReadFromJsonAsync<JobResponse>(JsonOptions, ct);
    }

    /// <summary>
    /// 작업 상태 조회
    /// </summary>
    public async Task<JobResponse?> GetJobAsync(Guid jobId, CancellationToken ct = default)
    {
        var response = await _http.GetAsync($"/api/v1/jobs/{jobId}", ct);

        if (!response.IsSuccessStatusCode)
            return null;

        return await response.Content.ReadFromJsonAsync<JobResponse>(JsonOptions, ct);
    }

    /// <summary>
    /// 작업 스텝 조회
    /// </summary>
    public async Task<List<StepResponse>?> GetJobStepsAsync(Guid jobId, CancellationToken ct = default)
    {
        var response = await _http.GetAsync($"/api/v1/jobs/{jobId}/steps", ct);

        if (!response.IsSuccessStatusCode)
            return null;

        return await response.Content.ReadFromJsonAsync<List<StepResponse>>(JsonOptions, ct);
    }

    /// <summary>
    /// 작업이 완료될 때까지 폴링하며 진행 상황 반환
    /// </summary>
    public async IAsyncEnumerable<JobProgress> WatchJobAsync(
        Guid jobId,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        var lastStepCount = 0;

        while (!ct.IsCancellationRequested)
        {
            var job = await GetJobAsync(jobId, ct);
            if (job == null)
            {
                yield return new JobProgress { Status = "Error", Message = "Job not found" };
                yield break;
            }

            var steps = await GetJobStepsAsync(jobId, ct);

            // 새로운 스텝이 있으면 반환
            if (steps != null && steps.Count > lastStepCount)
            {
                for (int i = lastStepCount; i < steps.Count; i++)
                {
                    yield return new JobProgress
                    {
                        Status = "Step",
                        StepNumber = i + 1,
                        Action = steps[i].Action,
                        Plugin = steps[i].Plugin,
                        Result = steps[i].Result,
                        Success = steps[i].Success,
                        Duration = steps[i].Duration
                    };
                }
                lastStepCount = steps.Count;
            }

            // 작업 완료 체크
            if (job.Status is "Completed" or "Failed" or "Cancelled")
            {
                yield return new JobProgress
                {
                    Status = job.Status,
                    Message = job.Result ?? job.Error,
                    TotalSteps = lastStepCount
                };
                yield break;
            }

            // 진행 중이면 현재 상태 반환
            yield return new JobProgress
            {
                Status = "Processing",
                CurrentStep = lastStepCount,
                Message = $"Processing... ({lastStepCount} steps completed)"
            };

            await Task.Delay(500, ct);
        }
    }

    /// <summary>
    /// Ollama LLM 직접 호출 (간단한 질문용)
    /// </summary>
    public async Task<string?> ChatAsync(string prompt, CancellationToken ct = default)
    {
        try
        {
            var request = new
            {
                model = "qwen2.5",
                messages = new[]
                {
                    new { role = "user", content = prompt }
                },
                stream = false
            };

            using var ollamaHttp = new HttpClient { BaseAddress = new Uri("http://localhost:11434") };
            var response = await ollamaHttp.PostAsJsonAsync("/api/chat", request, ct);

            if (!response.IsSuccessStatusCode)
                return null;

            var result = await response.Content.ReadFromJsonAsync<OllamaChatResponse>(JsonOptions, ct);
            return result?.Message?.Content;
        }
        catch
        {
            return null;
        }
    }

    public void Dispose() => _http.Dispose();
}

#region DTOs

public record CreateJobRequest
{
    public required GoalRequest Goal { get; init; }
    public JobOptions? Options { get; init; }
}

public record GoalRequest
{
    public required string Description { get; init; }
    public Dictionary<string, object>? Context { get; init; }
}

public record JobOptions
{
    public int MaxSteps { get; init; } = 20;
    public int Timeout { get; init; } = 300;
    public string Priority { get; init; } = "normal";
}

public record JobResponse
{
    public Guid Id { get; init; }
    public string Status { get; init; } = "";
    public string? Goal { get; init; }
    public string? Result { get; init; }
    public string? Error { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? CompletedAt { get; init; }
}

public record StepResponse
{
    public int StepNumber { get; init; }
    public string Action { get; init; } = "";
    public string Plugin { get; init; } = "";
    public string? Result { get; init; }
    public bool Success { get; init; }
    public long Duration { get; init; }
}

public record JobProgress
{
    public string Status { get; init; } = "";
    public int StepNumber { get; init; }
    public int CurrentStep { get; init; }
    public int TotalSteps { get; init; }
    public string? Action { get; init; }
    public string? Plugin { get; init; }
    public string? Result { get; init; }
    public string? Message { get; init; }
    public bool Success { get; init; }
    public long Duration { get; init; }
}

public record OllamaChatResponse
{
    public OllamaMessage? Message { get; init; }
}

public record OllamaMessage
{
    public string? Content { get; init; }
}

public class CoreApiException : Exception
{
    public CoreApiException(string message) : base(message) { }
}

#endregion
