using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace LaboMax.Shared;

/// <summary>
/// Central telemetry configuration for OpenTelemetry tracing and metrics.
/// </summary>
public static class Telemetry
{
    /// <summary>
    /// Service name for telemetry.
    /// </summary>
    public const string ServiceName = "LaboMax";

    /// <summary>
    /// Service version.
    /// </summary>
    public const string ServiceVersion = "2.0.0";

    /// <summary>
    /// Activity source for distributed tracing.
    /// </summary>
    public static readonly ActivitySource ActivitySource = new(ServiceName, ServiceVersion);

    /// <summary>
    /// Meter for metrics collection.
    /// </summary>
    public static readonly Meter Meter = new(ServiceName, ServiceVersion);

    // =========================================================================
    // Job Metrics
    // =========================================================================

    /// <summary>
    /// Counter for total jobs created.
    /// </summary>
    public static readonly Counter<long> JobsCreated = Meter.CreateCounter<long>(
        "labomax.jobs.created",
        description: "Total number of jobs created");

    /// <summary>
    /// Counter for jobs completed successfully.
    /// </summary>
    public static readonly Counter<long> JobsCompleted = Meter.CreateCounter<long>(
        "labomax.jobs.completed",
        description: "Total number of jobs completed successfully");

    /// <summary>
    /// Counter for jobs failed.
    /// </summary>
    public static readonly Counter<long> JobsFailed = Meter.CreateCounter<long>(
        "labomax.jobs.failed",
        description: "Total number of jobs failed");

    /// <summary>
    /// Histogram for job duration.
    /// </summary>
    public static readonly Histogram<double> JobDuration = Meter.CreateHistogram<double>(
        "labomax.jobs.duration",
        unit: "ms",
        description: "Job execution duration in milliseconds");

    /// <summary>
    /// Gauge for pending jobs.
    /// </summary>
    public static readonly ObservableGauge<int> PendingJobs = Meter.CreateObservableGauge(
        "labomax.jobs.pending",
        () => _pendingJobsCount,
        description: "Number of jobs waiting to be processed");

    private static int _pendingJobsCount;

    /// <summary>
    /// Updates the pending jobs count.
    /// </summary>
    public static void SetPendingJobs(int count) => _pendingJobsCount = count;

    // =========================================================================
    // LLM Metrics
    // =========================================================================

    /// <summary>
    /// Counter for LLM requests.
    /// </summary>
    public static readonly Counter<long> LlmRequests = Meter.CreateCounter<long>(
        "labomax.llm.requests",
        description: "Total LLM requests");

    /// <summary>
    /// Counter for LLM tokens used.
    /// </summary>
    public static readonly Counter<long> LlmTokensUsed = Meter.CreateCounter<long>(
        "labomax.llm.tokens",
        description: "Total LLM tokens used");

    /// <summary>
    /// Histogram for LLM latency.
    /// </summary>
    public static readonly Histogram<double> LlmLatency = Meter.CreateHistogram<double>(
        "labomax.llm.latency",
        unit: "ms",
        description: "LLM request latency in milliseconds");

    /// <summary>
    /// Counter for LLM errors.
    /// </summary>
    public static readonly Counter<long> LlmErrors = Meter.CreateCounter<long>(
        "labomax.llm.errors",
        description: "Total LLM errors");

    /// <summary>
    /// Counter for LLM cache hits.
    /// </summary>
    public static readonly Counter<long> LlmCacheHits = Meter.CreateCounter<long>(
        "labomax.llm.cache_hits",
        description: "LLM response cache hits");

    // =========================================================================
    // Plugin Metrics
    // =========================================================================

    /// <summary>
    /// Counter for plugin action invocations.
    /// </summary>
    public static readonly Counter<long> PluginActions = Meter.CreateCounter<long>(
        "labomax.plugin.actions",
        description: "Total plugin action invocations");

    /// <summary>
    /// Histogram for plugin action duration.
    /// </summary>
    public static readonly Histogram<double> PluginActionDuration = Meter.CreateHistogram<double>(
        "labomax.plugin.action_duration",
        unit: "ms",
        description: "Plugin action duration in milliseconds");

    /// <summary>
    /// Counter for plugin errors.
    /// </summary>
    public static readonly Counter<long> PluginErrors = Meter.CreateCounter<long>(
        "labomax.plugin.errors",
        description: "Total plugin errors");

    // =========================================================================
    // Security Metrics
    // =========================================================================

    /// <summary>
    /// Counter for safety budget exceeded events.
    /// </summary>
    public static readonly Counter<long> SafetyBudgetExceeded = Meter.CreateCounter<long>(
        "labomax.security.safety_budget_exceeded",
        description: "Total safety budget exceeded events");

    /// <summary>
    /// Counter for policy denials.
    /// </summary>
    public static readonly Counter<long> PolicyDenials = Meter.CreateCounter<long>(
        "labomax.security.policy_denials",
        description: "Total policy denials");

    // =========================================================================
    // Circuit Breaker Metrics
    // =========================================================================

    /// <summary>
    /// Counter for circuit breaker state changes.
    /// </summary>
    public static readonly Counter<long> CircuitBreakerStateChanges = Meter.CreateCounter<long>(
        "labomax.circuit_breaker.state_changes",
        description: "Circuit breaker state changes");

    /// <summary>
    /// Counter for rejected requests due to open circuit.
    /// </summary>
    public static readonly Counter<long> CircuitBreakerRejections = Meter.CreateCounter<long>(
        "labomax.circuit_breaker.rejections",
        description: "Requests rejected due to open circuit breaker");

    /// <summary>
    /// Counter for circuit breaker trips (open events).
    /// </summary>
    public static readonly Counter<long> CircuitBreakerTrips = Meter.CreateCounter<long>(
        "labomax.circuit_breaker.trips",
        description: "Circuit breaker trip events");

    /// <summary>
    /// Counter for self-healing recovery attempts.
    /// </summary>
    public static readonly Counter<long> SelfHealingRecoveries = Meter.CreateCounter<long>(
        "labomax.health.self_healing_recoveries",
        description: "Successful self-healing recovery attempts");

    /// <summary>
    /// Counter for LLM firewall blocks.
    /// </summary>
    public static readonly Counter<long> LlmFirewallBlocks = Meter.CreateCounter<long>(
        "labomax.llm.firewall_blocks",
        description: "Requests blocked by LLM firewall");

    // =========================================================================
    // RAG Metrics
    // =========================================================================

    /// <summary>
    /// Counter for RAG collections created.
    /// </summary>
    public static readonly Counter<long> RagCollectionsCreated = Meter.CreateCounter<long>(
        "labomax.rag.collections_created",
        description: "Total RAG collections created");

    /// <summary>
    /// Counter for documents ingested.
    /// </summary>
    public static readonly Counter<long> RagDocumentsIngested = Meter.CreateCounter<long>(
        "labomax.rag.documents_ingested",
        description: "Total documents ingested into RAG");

    /// <summary>
    /// Counter for chunks created during ingestion.
    /// </summary>
    public static readonly Counter<long> RagChunksCreated = Meter.CreateCounter<long>(
        "labomax.rag.chunks_created",
        description: "Total chunks created from documents");

    /// <summary>
    /// Counter for RAG searches performed.
    /// </summary>
    public static readonly Counter<long> RagSearches = Meter.CreateCounter<long>(
        "labomax.rag.searches",
        description: "Total RAG similarity searches");

    /// <summary>
    /// Histogram for RAG search latency.
    /// </summary>
    public static readonly Histogram<double> RagSearchLatency = Meter.CreateHistogram<double>(
        "labomax.rag.search_latency",
        unit: "ms",
        description: "RAG search latency in milliseconds");

    /// <summary>
    /// Counter for conversations created.
    /// </summary>
    public static readonly Counter<long> RagConversationsCreated = Meter.CreateCounter<long>(
        "labomax.rag.conversations_created",
        description: "Total RAG conversations created");

    /// <summary>
    /// Counter for messages added to conversations.
    /// </summary>
    public static readonly Counter<long> RagMessagesAdded = Meter.CreateCounter<long>(
        "labomax.rag.messages_added",
        description: "Total messages added to RAG conversations");

    /// <summary>
    /// Histogram for embedding generation latency.
    /// </summary>
    public static readonly Histogram<double> RagEmbeddingLatency = Meter.CreateHistogram<double>(
        "labomax.rag.embedding_latency",
        unit: "ms",
        description: "Embedding generation latency in milliseconds");

    /// <summary>
    /// Counter for embedding requests.
    /// </summary>
    public static readonly Counter<long> RagEmbeddingRequests = Meter.CreateCounter<long>(
        "labomax.rag.embedding_requests",
        description: "Total embedding generation requests");

    // =========================================================================
    // Resource Metrics
    // =========================================================================

    /// <summary>
    /// Gauge for memory usage.
    /// </summary>
    public static readonly ObservableGauge<long> MemoryUsage = Meter.CreateObservableGauge(
        "labomax.memory.used_bytes",
        () => GC.GetTotalMemory(false),
        unit: "bytes",
        description: "Memory used by the process");

    // =========================================================================
    // Tracing Helpers
    // =========================================================================

    /// <summary>
    /// Starts a new activity with the given name.
    /// </summary>
    public static Activity? StartActivity(string name, ActivityKind kind = ActivityKind.Internal)
    {
        return ActivitySource.StartActivity(name, kind);
    }

    /// <summary>
    /// Starts a new job activity.
    /// </summary>
    public static Activity? StartJobActivity(string jobId, string goalDescription)
    {
        var activity = ActivitySource.StartActivity("Job.Execute", ActivityKind.Internal);
        activity?.SetTag("job.id", jobId);
        activity?.SetTag("job.goal", TruncateForTag(goalDescription, 200));
        return activity;
    }

    /// <summary>
    /// Starts a new step activity.
    /// </summary>
    public static Activity? StartStepActivity(string stepId, string stepName, string pluginId)
    {
        var activity = ActivitySource.StartActivity("Step.Execute", ActivityKind.Internal);
        activity?.SetTag("step.id", stepId);
        activity?.SetTag("step.name", stepName);
        activity?.SetTag("plugin.id", pluginId);
        return activity;
    }

    /// <summary>
    /// Starts a new LLM request activity.
    /// </summary>
    public static Activity? StartLlmActivity(string provider, string? modelId)
    {
        var activity = ActivitySource.StartActivity("LLM.Complete", ActivityKind.Client);
        activity?.SetTag("llm.provider", provider);
        if (modelId is not null)
        {
            activity?.SetTag("llm.model", modelId);
        }
        return activity;
    }

    /// <summary>
    /// Starts a new plugin action activity.
    /// </summary>
    public static Activity? StartPluginActivity(string pluginId, string actionName)
    {
        var activity = ActivitySource.StartActivity("Plugin.Action", ActivityKind.Internal);
        activity?.SetTag("plugin.id", pluginId);
        activity?.SetTag("action.name", actionName);
        return activity;
    }

    /// <summary>
    /// Records an error on the current activity.
    /// </summary>
    public static void RecordException(Activity? activity, Exception exception)
    {
        if (activity is null) return;

        activity.SetStatus(ActivityStatusCode.Error, exception.Message);
        // Record exception details as tags (compatible with OpenTelemetry semantic conventions)
        var exceptionEvent = new ActivityEvent("exception", tags: new ActivityTagsCollection
        {
            { "exception.type", exception.GetType().FullName },
            { "exception.message", exception.Message },
            { "exception.stacktrace", exception.StackTrace ?? string.Empty }
        });
        activity.AddEvent(exceptionEvent);
    }

    /// <summary>
    /// Records an error on the current activity.
    /// </summary>
    public static void RecordError(Activity? activity, Error error)
    {
        if (activity is null) return;

        activity.SetStatus(ActivityStatusCode.Error, error.Message);
        activity.SetTag("error.code", error.Code);
        activity.SetTag("error.category", error.Category.ToString());
    }

    private static string TruncateForTag(string value, int maxLength)
    {
        return value.Length <= maxLength ? value : value[..maxLength] + "...";
    }
}
