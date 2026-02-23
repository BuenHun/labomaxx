using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace LaboMax.Core.Tracing;

/// <summary>
/// OpenTelemetry 분산 추적 및 메트릭 설정.
/// 전체 요청 흐름을 추적하고 성능 메트릭을 수집합니다.
/// </summary>
public static class OpenTelemetrySetup
{
    // Activity Source for distributed tracing
    public static readonly ActivitySource ActivitySource = new("LaboMax", "1.0.0");

    // Meter for metrics
    public static readonly Meter Meter = new("LaboMax", "1.0.0");

    // Counters
    public static readonly Counter<long> JobsCreated = Meter.CreateCounter<long>(
        "labomax.jobs.created",
        description: "Number of jobs created");

    public static readonly Counter<long> JobsCompleted = Meter.CreateCounter<long>(
        "labomax.jobs.completed",
        description: "Number of jobs completed");

    public static readonly Counter<long> JobsFailed = Meter.CreateCounter<long>(
        "labomax.jobs.failed",
        description: "Number of jobs failed");

    public static readonly Counter<long> LlmRequests = Meter.CreateCounter<long>(
        "labomax.llm.requests",
        description: "Number of LLM API requests");

    public static readonly Counter<long> LlmTokensUsed = Meter.CreateCounter<long>(
        "labomax.llm.tokens",
        description: "Total LLM tokens used");

    public static readonly Counter<long> PluginExecutions = Meter.CreateCounter<long>(
        "labomax.plugins.executions",
        description: "Number of plugin action executions");

    // Histograms
    public static readonly Histogram<double> JobDuration = Meter.CreateHistogram<double>(
        "labomax.jobs.duration",
        unit: "seconds",
        description: "Job execution duration");

    public static readonly Histogram<double> LlmLatency = Meter.CreateHistogram<double>(
        "labomax.llm.latency",
        unit: "milliseconds",
        description: "LLM request latency");

    public static readonly Histogram<double> PluginLatency = Meter.CreateHistogram<double>(
        "labomax.plugins.latency",
        unit: "milliseconds",
        description: "Plugin execution latency");

    // Gauges (using ObservableGauge)
    private static int _activeJobs = 0;
    private static int _queueDepth = 0;

    static OpenTelemetrySetup()
    {
        Meter.CreateObservableGauge(
            "labomax.jobs.active",
            () => _activeJobs,
            description: "Number of currently active jobs");

        Meter.CreateObservableGauge(
            "labomax.queue.depth",
            () => _queueDepth,
            description: "Current queue depth");
    }

    public static void SetActiveJobs(int count) => _activeJobs = count;
    public static void SetQueueDepth(int depth) => _queueDepth = depth;
}

/// <summary>
/// 분산 추적을 위한 확장 메서드.
/// </summary>
public static class TelemetryExtensions
{
    /// <summary>
    /// 새로운 추적 스팬 시작.
    /// </summary>
    public static Activity? StartActivity(string name, ActivityKind kind = ActivityKind.Internal)
    {
        return OpenTelemetrySetup.ActivitySource.StartActivity(name, kind);
    }

    /// <summary>
    /// 작업 추적 시작.
    /// </summary>
    public static Activity? StartJobActivity(string jobId, string goal)
    {
        var activity = OpenTelemetrySetup.ActivitySource.StartActivity("Job.Execute", ActivityKind.Internal);
        activity?.SetTag("job.id", jobId);
        activity?.SetTag("job.goal", goal.Length > 100 ? goal[..100] + "..." : goal);
        return activity;
    }

    /// <summary>
    /// LLM 요청 추적 시작.
    /// </summary>
    public static Activity? StartLlmActivity(string provider, string model)
    {
        var activity = OpenTelemetrySetup.ActivitySource.StartActivity("LLM.Request", ActivityKind.Client);
        activity?.SetTag("llm.provider", provider);
        activity?.SetTag("llm.model", model);
        return activity;
    }

    /// <summary>
    /// 플러그인 실행 추적 시작.
    /// </summary>
    public static Activity? StartPluginActivity(string pluginId, string actionId)
    {
        var activity = OpenTelemetrySetup.ActivitySource.StartActivity("Plugin.Execute", ActivityKind.Internal);
        activity?.SetTag("plugin.id", pluginId);
        activity?.SetTag("plugin.action", actionId);
        return activity;
    }

    /// <summary>
    /// 스팬에 에러 정보 추가.
    /// </summary>
    public static void RecordError(this Activity? activity, Exception ex)
    {
        activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
        activity?.SetTag("error.type", ex.GetType().Name);
        activity?.SetTag("error.message", ex.Message);
        activity?.SetTag("error.stacktrace", ex.StackTrace);
    }

    /// <summary>
    /// 스팬에 성공 상태 설정.
    /// </summary>
    public static void RecordSuccess(this Activity? activity)
    {
        activity?.SetStatus(ActivityStatusCode.Ok);
    }

    /// <summary>
    /// 스팬에 커스텀 태그 추가.
    /// </summary>
    public static void AddTag(this Activity? activity, string key, object? value)
    {
        activity?.SetTag(key, value?.ToString());
    }

    /// <summary>
    /// 스팬에 이벤트 추가.
    /// </summary>
    public static void AddEvent(this Activity? activity, string name, params KeyValuePair<string, object?>[] tags)
    {
        var activityTags = new ActivityTagsCollection(
            tags.Select(t => new KeyValuePair<string, object?>(t.Key, t.Value)));
        activity?.AddEvent(new ActivityEvent(name, tags: activityTags));
    }
}

/// <summary>
/// 자동 스팬 관리를 위한 Disposable 래퍼.
/// </summary>
public sealed class TracingScope : IDisposable
{
    private readonly Activity? _activity;
    private readonly Stopwatch _stopwatch;
    private readonly Action<double>? _recordDuration;
    private bool _disposed;

    public TracingScope(Activity? activity, Action<double>? recordDuration = null)
    {
        _activity = activity;
        _recordDuration = recordDuration;
        _stopwatch = Stopwatch.StartNew();
    }

    public void SetSuccess()
    {
        _activity?.RecordSuccess();
    }

    public void SetError(Exception ex)
    {
        _activity?.RecordError(ex);
    }

    public void AddTag(string key, object? value)
    {
        _activity?.AddTag(key, value);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _stopwatch.Stop();
        _recordDuration?.Invoke(_stopwatch.Elapsed.TotalMilliseconds);
        _activity?.Dispose();
    }
}

/// <summary>
/// 추적 스코프 팩토리.
/// </summary>
public static class Tracing
{
    public static TracingScope StartJob(string jobId, string goal)
    {
        var activity = TelemetryExtensions.StartJobActivity(jobId, goal);
        OpenTelemetrySetup.JobsCreated.Add(1);
        return new TracingScope(activity, ms =>
            OpenTelemetrySetup.JobDuration.Record(ms / 1000.0));
    }

    public static TracingScope StartLlmRequest(string provider, string model)
    {
        var activity = TelemetryExtensions.StartLlmActivity(provider, model);
        OpenTelemetrySetup.LlmRequests.Add(1, new KeyValuePair<string, object?>("provider", provider));
        return new TracingScope(activity, ms =>
            OpenTelemetrySetup.LlmLatency.Record(ms, new KeyValuePair<string, object?>("provider", provider)));
    }

    public static TracingScope StartPluginExecution(string pluginId, string actionId)
    {
        var activity = TelemetryExtensions.StartPluginActivity(pluginId, actionId);
        OpenTelemetrySetup.PluginExecutions.Add(1, new KeyValuePair<string, object?>("plugin", pluginId));
        return new TracingScope(activity, ms =>
            OpenTelemetrySetup.PluginLatency.Record(ms, new KeyValuePair<string, object?>("plugin", pluginId)));
    }

    public static void RecordJobCompleted(bool success)
    {
        if (success)
            OpenTelemetrySetup.JobsCompleted.Add(1);
        else
            OpenTelemetrySetup.JobsFailed.Add(1);
    }

    public static void RecordLlmTokens(string provider, int promptTokens, int completionTokens)
    {
        OpenTelemetrySetup.LlmTokensUsed.Add(promptTokens,
            new KeyValuePair<string, object?>("provider", provider),
            new KeyValuePair<string, object?>("type", "prompt"));

        OpenTelemetrySetup.LlmTokensUsed.Add(completionTokens,
            new KeyValuePair<string, object?>("provider", provider),
            new KeyValuePair<string, object?>("type", "completion"));
    }
}
