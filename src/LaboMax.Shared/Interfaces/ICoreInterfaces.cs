using LaboMax.Shared.Models;

namespace LaboMax.Shared.Interfaces;

/// <summary>
/// Main workflow engine interface for executing plan graphs.
/// </summary>
public interface IWorkflowEngine
{
    /// <summary>
    /// Executes a plan graph and returns the workflow run result.
    /// </summary>
    Task<Result<WorkflowRun>> ExecuteAsync(PlanGraph plan, JobId jobId, CancellationToken ct = default);

    /// <summary>
    /// Plans a goal and generates a plan graph.
    /// </summary>
    Task<Result<PlanGraph>> PlanAsync(Goal goal, IExecutionContext context, CancellationToken ct = default);

    /// <summary>
    /// Cancels a running workflow.
    /// </summary>
    Task<Result<Unit>> CancelAsync(Guid runId, CancellationToken ct = default);

    /// <summary>
    /// Gets the status of a workflow run.
    /// </summary>
    Task<Result<WorkflowRun>> GetRunStatusAsync(Guid runId, CancellationToken ct = default);
}

/// <summary>
/// LLM Gateway for multi-provider LLM access.
/// </summary>
public interface ILlmGateway
{
    /// <summary>
    /// Sends a completion request to the LLM.
    /// </summary>
    Task<Result<Completion>> CompleteAsync(
        Prompt prompt,
        ModelSelection? selection = null,
        CancellationToken ct = default);

    /// <summary>
    /// Generates embeddings for the given texts.
    /// </summary>
    Task<Result<Embedding[]>> EmbedAsync(
        string[] texts,
        string? modelId = null,
        CancellationToken ct = default);

    /// <summary>
    /// Streams a completion response.
    /// </summary>
    IAsyncEnumerable<Result<string>> StreamCompleteAsync(
        Prompt prompt,
        ModelSelection? selection = null,
        CancellationToken ct = default);

    /// <summary>
    /// Gets available providers and their models.
    /// </summary>
    Task<IReadOnlyList<LlmProviderConfig>> GetProvidersAsync(CancellationToken ct = default);

    /// <summary>
    /// Gets current token/cost usage.
    /// </summary>
    Task<TokenUsage> GetUsageAsync(DateTimeOffset? since = null, CancellationToken ct = default);
}

/// <summary>
/// Audit log for tracking all operations.
/// </summary>
public interface IAuditLog
{
    /// <summary>
    /// Logs an audit event.
    /// </summary>
    Task<Result<Unit>> LogAsync(AuditEvent evt, CancellationToken ct = default);

    /// <summary>
    /// Queries audit events.
    /// </summary>
    Task<Result<IReadOnlyList<AuditEvent>>> QueryAsync(AuditQuery query, CancellationToken ct = default);

    /// <summary>
    /// Gets audit statistics.
    /// </summary>
    Task<Result<AuditStats>> GetStatsAsync(DateTimeOffset? since = null, CancellationToken ct = default);
}

/// <summary>
/// Health monitor for system health checks.
/// </summary>
public interface IHealthMonitor
{
    /// <summary>
    /// Gets the current health status.
    /// </summary>
    Task<HealthStatus> GetHealthAsync(CancellationToken ct = default);

    /// <summary>
    /// Reports component health status.
    /// </summary>
    Task ReportComponentHealthAsync(string componentId, ComponentHealth health, CancellationToken ct = default);

    /// <summary>
    /// Gets circuit breaker status for a specific resource.
    /// </summary>
    Task<CircuitBreakerStatus> GetCircuitBreakerStatusAsync(string resourceId, CancellationToken ct = default);

    /// <summary>
    /// Gets all circuit breaker statuses.
    /// </summary>
    Task<IReadOnlyList<CircuitBreakerStatus>> GetAllCircuitBreakersAsync(CancellationToken ct = default);

    /// <summary>
    /// Resets a circuit breaker to the closed state.
    /// </summary>
    Task ResetCircuitBreakerAsync(string resourceId, CancellationToken ct = default);
}

/// <summary>
/// Policy engine for guardrails and safety.
/// </summary>
public interface IPolicyEngine
{
    /// <summary>
    /// Evaluates if an action is allowed.
    /// </summary>
    Task<Result<PolicyDecision>> EvaluateAsync(
        ActionInput action,
        IExecutionContext context,
        CancellationToken ct = default);

    /// <summary>
    /// Registers a custom policy.
    /// </summary>
    Task<Result<Unit>> RegisterPolicyAsync(IPolicy policy, CancellationToken ct = default);

    /// <summary>
    /// Lists all registered policies.
    /// </summary>
    Task<Result<IReadOnlyList<PolicyInfo>>> ListPoliciesAsync(CancellationToken ct = default);
}


/// <summary>
/// Execution context for workflows and actions.
/// </summary>
public interface IExecutionContext
{
    /// <summary>
    /// Current job ID.
    /// </summary>
    JobId JobId { get; }

    /// <summary>
    /// Distributed trace ID.
    /// </summary>
    string TraceId { get; }

    /// <summary>
    /// Gets a value from the context.
    /// </summary>
    T? Get<T>(string key);

    /// <summary>
    /// Sets a value in the context.
    /// </summary>
    void Set<T>(string key, T value);

    /// <summary>
    /// Gets all context variables.
    /// </summary>
    IReadOnlyDictionary<string, object> GetAll();
}

/// <summary>
/// Secrets manager for secure credential storage.
/// </summary>
public interface ISecretsManager
{
    /// <summary>
    /// Gets a secret value.
    /// </summary>
    Task<Result<string>> GetSecretAsync(string key, CancellationToken ct = default);

    /// <summary>
    /// Sets a secret value.
    /// </summary>
    Task<Result<Unit>> SetSecretAsync(string key, string value, CancellationToken ct = default);

    /// <summary>
    /// Deletes a secret.
    /// </summary>
    Task<Result<Unit>> DeleteSecretAsync(string key, CancellationToken ct = default);

    /// <summary>
    /// Lists all secret keys (not values).
    /// </summary>
    Task<Result<IReadOnlyList<string>>> ListSecretsAsync(CancellationToken ct = default);
}

/// <summary>
/// Durable queue for message persistence with generic payload support.
/// </summary>
public interface IDurableQueue
{
    /// <summary>
    /// Enqueues a message to a queue.
    /// </summary>
    Task<Result<string>> EnqueueAsync<T>(
        string queueName,
        T payload,
        int priority = 0,
        DateTimeOffset? scheduledAt = null,
        CancellationToken ct = default);

    /// <summary>
    /// Dequeues the next pending message from a queue.
    /// </summary>
    Task<Result<QueueMessage<T>?>> DequeueAsync<T>(
        string queueName,
        TimeSpan lockDuration,
        CancellationToken ct = default);

    /// <summary>
    /// Marks a message as completed.
    /// </summary>
    Task<Result<Unit>> CompleteAsync(string messageId, CancellationToken ct = default);

    /// <summary>
    /// Marks a message as failed with optional retry.
    /// </summary>
    Task<Result<Unit>> FailAsync(
        string messageId,
        string errorMessage,
        bool retry = true,
        CancellationToken ct = default);

    /// <summary>
    /// Gets queue statistics.
    /// </summary>
    Task<Result<QueueStats>> GetStatsAsync(string queueName, CancellationToken ct = default);

    /// <summary>
    /// Gets the count of pending messages in a queue.
    /// </summary>
    Task<Result<int>> GetPendingCountAsync(string queueName, CancellationToken ct = default);

    /// <summary>
    /// Updates a job message in the queue.
    /// </summary>
    Task<Result<Unit>> UpdateJobAsync<T>(string messageId, T updatedPayload, CancellationToken ct = default);

    /// <summary>
    /// Gets a job by its ID.
    /// </summary>
    Task<Result<Job?>> GetJobAsync(string jobId, CancellationToken ct = default);

    /// <summary>
    /// Gets jobs by status.
    /// </summary>
    Task<Result<IReadOnlyList<Job>>> GetJobsByStatusAsync(JobStatus status, int limit = 100, CancellationToken ct = default);
}

/// <summary>
/// LLM client interface for individual provider clients.
/// </summary>
public interface ILlmClient
{
    /// <summary>
    /// Provider identifier.
    /// </summary>
    string ProviderId { get; }

    /// <summary>
    /// Sends a completion request to the LLM.
    /// </summary>
    Task<Result<LlmResponse>> CompleteAsync(
        LlmRequest request,
        CancellationToken ct = default);

    /// <summary>
    /// Streams a completion response.
    /// </summary>
    IAsyncEnumerable<Result<LlmStreamChunk>> StreamAsync(
        LlmRequest request,
        CancellationToken ct = default);

    /// <summary>
    /// Generates embeddings for the given texts.
    /// </summary>
    Task<Result<LlmEmbedding[]>> EmbedAsync(
        string[] texts,
        string? modelId = null,
        CancellationToken ct = default);

    /// <summary>
    /// Checks if the client is available.
    /// </summary>
    Task<bool> IsAvailableAsync(CancellationToken ct = default);
}

/// <summary>
/// Policy interface for custom policy implementations.
/// </summary>
public interface IPolicy
{
    string Name { get; }
    string Description { get; }
    int Priority { get; }
    Task<PolicyEvaluation> EvaluateAsync(PolicyContext context, CancellationToken ct = default);
}
