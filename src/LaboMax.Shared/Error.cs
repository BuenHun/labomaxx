using System.Text.Json.Serialization;

namespace LaboMax.Shared;

/// <summary>
/// Represents a domain error with code, message, and optional details.
/// </summary>
/// <remarks>
/// Architecture: Structured error handling following RFC 7807.
/// Thread Safety: Immutable, thread-safe.
/// </remarks>
public sealed record Error
{
    /// <summary>
    /// Creates an error with the specified code and message.
    /// </summary>
    public Error(string code, string message)
    {
        Code = code;
        Message = message;
    }

    /// <summary>
    /// Parameterless constructor for object initializer syntax.
    /// </summary>
    public Error() : this(string.Empty, string.Empty)
    {
    }

    /// <summary>
    /// Machine-readable error code (e.g., "ERR_AUTH_001").
    /// </summary>
    public string Code { get; init; }

    /// <summary>
    /// Human-readable error message.
    /// </summary>
    public string Message { get; init; }

    /// <summary>
    /// Error category for grouping and filtering.
    /// </summary>
    public ErrorCategory Category { get; init; } = ErrorCategory.Unknown;

    /// <summary>
    /// Additional details about the error.
    /// </summary>
    public IReadOnlyDictionary<string, object>? Details { get; init; }

    /// <summary>
    /// Inner error for error chaining.
    /// </summary>
    public Error? InnerError { get; init; }

    /// <summary>
    /// Timestamp when the error occurred.
    /// </summary>
    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>
    /// Correlation ID for tracing.
    /// </summary>
    public string? TraceId { get; init; }

    // =========================================================================
    // Factory Methods
    // =========================================================================

    /// <summary>
    /// Creates a not found error.
    /// </summary>
    public static Error NotFound(string message, string? entityType = null, string? entityId = null)
    {
        var details = new Dictionary<string, object>();
        if (entityType is not null) details["entityType"] = entityType;
        if (entityId is not null) details["entityId"] = entityId;

        return new Error
        {
            Code = ErrorCodes.NotFound,
            Message = message,
            Category = ErrorCategory.NotFound,
            Details = details.Count > 0 ? details : null
        };
    }

    /// <summary>
    /// Creates a validation error.
    /// </summary>
    public static Error Validation(string message, IDictionary<string, string[]>? fieldErrors = null)
    {
        var details = fieldErrors?.ToDictionary(
            kvp => kvp.Key,
            kvp => (object)kvp.Value);

        return new Error
        {
            Code = ErrorCodes.ValidationFailed,
            Message = message,
            Category = ErrorCategory.Validation,
            Details = details
        };
    }

    /// <summary>
    /// Creates an unauthorized error.
    /// </summary>
    public static Error Unauthorized(string message = "Authentication required")
    {
        return new Error
        {
            Code = ErrorCodes.Unauthorized,
            Message = message,
            Category = ErrorCategory.Authentication
        };
    }

    /// <summary>
    /// Creates a forbidden error.
    /// </summary>
    public static Error Forbidden(string message = "Access denied")
    {
        return new Error
        {
            Code = ErrorCodes.Forbidden,
            Message = message,
            Category = ErrorCategory.Authorization
        };
    }

    /// <summary>
    /// Creates a conflict error.
    /// </summary>
    public static Error Conflict(string message, string? conflictType = null)
    {
        var details = conflictType is not null
            ? new Dictionary<string, object> { ["conflictType"] = conflictType }
            : null;

        return new Error
        {
            Code = ErrorCodes.Conflict,
            Message = message,
            Category = ErrorCategory.Conflict,
            Details = details
        };
    }

    /// <summary>
    /// Creates an internal error (hides sensitive details).
    /// </summary>
    public static Error Internal(string message = "An unexpected error occurred")
    {
        return new Error
        {
            Code = ErrorCodes.Internal,
            Message = message,
            Category = ErrorCategory.Internal
        };
    }

    /// <summary>
    /// Creates an error from an exception.
    /// </summary>
    public static Error FromException(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception switch
        {
            ArgumentNullException ex => Validation($"Required parameter missing: {ex.ParamName}"),
            ArgumentException ex => Validation(ex.Message),
            InvalidOperationException ex => new Error
            {
                Code = ErrorCodes.InvalidOperation,
                Message = ex.Message,
                Category = ErrorCategory.Logic
            },
            OperationCanceledException => new Error
            {
                Code = ErrorCodes.Cancelled,
                Message = "Operation was cancelled",
                Category = ErrorCategory.Cancellation
            },
            TimeoutException => new Error
            {
                Code = ErrorCodes.Timeout,
                Message = "Operation timed out",
                Category = ErrorCategory.Timeout
            },
            _ => Internal()
        };
    }

    /// <summary>
    /// Creates a timeout error.
    /// </summary>
    public static Error Timeout(string message = "Operation timed out", int? timeoutMs = null)
    {
        var details = timeoutMs.HasValue
            ? new Dictionary<string, object> { ["timeoutMs"] = timeoutMs.Value }
            : null;

        return new Error
        {
            Code = ErrorCodes.Timeout,
            Message = message,
            Category = ErrorCategory.Timeout,
            Details = details
        };
    }

    /// <summary>
    /// Creates a rate limited error.
    /// </summary>
    public static Error RateLimited(string message = "Rate limit exceeded", int? retryAfterSeconds = null)
    {
        var details = retryAfterSeconds.HasValue
            ? new Dictionary<string, object> { ["retryAfterSeconds"] = retryAfterSeconds.Value }
            : null;

        return new Error
        {
            Code = ErrorCodes.RateLimited,
            Message = message,
            Category = ErrorCategory.RateLimit,
            Details = details
        };
    }

    /// <summary>
    /// Creates an external service error.
    /// </summary>
    public static Error ExternalService(string serviceName, string message, int? statusCode = null)
    {
        var details = new Dictionary<string, object>
        {
            ["serviceName"] = serviceName
        };
        if (statusCode.HasValue)
        {
            details["statusCode"] = statusCode.Value;
        }

        return new Error
        {
            Code = ErrorCodes.ExternalServiceError,
            Message = message,
            Category = ErrorCategory.External,
            Details = details
        };
    }

    /// <summary>
    /// Creates a resource exhausted error.
    /// </summary>
    public static Error ResourceExhausted(string resource, string message)
    {
        return new Error
        {
            Code = ErrorCodes.ResourceExhausted,
            Message = message,
            Category = ErrorCategory.Resource,
            Details = new Dictionary<string, object> { ["resource"] = resource }
        };
    }

    /// <summary>
    /// Creates a circuit breaker open error.
    /// </summary>
    public static Error CircuitBreakerOpen(string serviceName, TimeSpan? retryAfter = null)
    {
        var details = new Dictionary<string, object>
        {
            ["serviceName"] = serviceName
        };
        if (retryAfter.HasValue)
        {
            details["retryAfterMs"] = retryAfter.Value.TotalMilliseconds;
        }

        return new Error
        {
            Code = ErrorCodes.CircuitBreakerOpen,
            Message = $"Circuit breaker is open for {serviceName}",
            Category = ErrorCategory.CircuitBreaker,
            Details = details
        };
    }

    /// <summary>
    /// Creates an LLM error.
    /// </summary>
    public static Error LlmError(string provider, string message, string? errorType = null)
    {
        var details = new Dictionary<string, object>
        {
            ["provider"] = provider
        };
        if (errorType is not null)
        {
            details["errorType"] = errorType;
        }

        return new Error
        {
            Code = ErrorCodes.LlmError,
            Message = message,
            Category = ErrorCategory.Llm,
            Details = details
        };
    }

    /// <summary>
    /// Creates a plugin error.
    /// </summary>
    public static Error PluginError(string pluginId, string message, string? actionName = null)
    {
        var details = new Dictionary<string, object>
        {
            ["pluginId"] = pluginId
        };
        if (actionName is not null)
        {
            details["actionName"] = actionName;
        }

        return new Error
        {
            Code = ErrorCodes.PluginError,
            Message = message,
            Category = ErrorCategory.Plugin,
            Details = details
        };
    }

    /// <summary>
    /// Creates a security error.
    /// </summary>
    public static Error Security(string message, string? securityType = null)
    {
        var details = securityType is not null
            ? new Dictionary<string, object> { ["securityType"] = securityType }
            : null;

        return new Error
        {
            Code = ErrorCodes.SecurityViolation,
            Message = message,
            Category = ErrorCategory.Security,
            Details = details
        };
    }

    /// <summary>
    /// Creates a safety budget exceeded error.
    /// </summary>
    public static Error SafetyBudgetExceeded(string message)
    {
        return new Error
        {
            Code = ErrorCodes.SafetyBudgetExceeded,
            Message = message,
            Category = ErrorCategory.Security
        };
    }

    /// <summary>
    /// Creates an external error (shorthand for ExternalService).
    /// </summary>
    public static Error External(string message)
    {
        return new Error
        {
            Code = ErrorCodes.ExternalServiceError,
            Message = message,
            Category = ErrorCategory.External
        };
    }

    /// <summary>
    /// Creates a configuration error.
    /// </summary>
    public static Error Configuration(string message)
    {
        return new Error
        {
            Code = ErrorCodes.ConfigurationError,
            Message = message,
            Category = ErrorCategory.Validation
        };
    }

    /// <summary>
    /// Wraps this error with additional context.
    /// </summary>
    public Error Wrap(string message)
    {
        return this with
        {
            Message = message,
            InnerError = this
        };
    }

    /// <summary>
    /// Adds trace ID to the error.
    /// </summary>
    public Error WithTraceId(string traceId)
    {
        return this with { TraceId = traceId };
    }

    /// <summary>
    /// Adds details to the error.
    /// </summary>
    public Error WithDetails(IReadOnlyDictionary<string, object> details)
    {
        return this with { Details = details };
    }

    public override string ToString()
    {
        return $"[{Code}] {Message}";
    }
}

/// <summary>
/// Standard error codes used throughout the system.
/// </summary>
public static class ErrorCodes
{
    // General
    public const string NotFound = "ERR_NOT_FOUND";
    public const string ValidationFailed = "ERR_VALIDATION";
    public const string Unauthorized = "ERR_UNAUTHORIZED";
    public const string Forbidden = "ERR_FORBIDDEN";
    public const string Conflict = "ERR_CONFLICT";
    public const string Internal = "ERR_INTERNAL";
    public const string InvalidOperation = "ERR_INVALID_OPERATION";
    public const string Cancelled = "ERR_CANCELLED";
    public const string Timeout = "ERR_TIMEOUT";
    public const string RateLimited = "ERR_RATE_LIMITED";
    public const string ConfigurationError = "ERR_CONFIGURATION";

    // External Services
    public const string ExternalServiceError = "ERR_EXTERNAL_SERVICE";
    public const string CircuitBreakerOpen = "ERR_CIRCUIT_BREAKER_OPEN";

    // Resources
    public const string ResourceExhausted = "ERR_RESOURCE_EXHAUSTED";

    // LLM
    public const string LlmError = "ERR_LLM";
    public const string LlmPromptInjection = "ERR_LLM_PROMPT_INJECTION";
    public const string LlmHallucination = "ERR_LLM_HALLUCINATION";
    public const string LlmBudgetExceeded = "ERR_LLM_BUDGET_EXCEEDED";

    // Plugin
    public const string PluginError = "ERR_PLUGIN";
    public const string PluginNotFound = "ERR_PLUGIN_NOT_FOUND";
    public const string PluginSignatureInvalid = "ERR_PLUGIN_SIGNATURE_INVALID";
    public const string PluginPermissionDenied = "ERR_PLUGIN_PERMISSION_DENIED";

    // Security
    public const string SecurityViolation = "ERR_SECURITY_VIOLATION";
    public const string SafetyBudgetExceeded = "ERR_SAFETY_BUDGET_EXCEEDED";

    // Workflow
    public const string WorkflowStepFailed = "ERR_WORKFLOW_STEP_FAILED";
    public const string WorkflowRollbackFailed = "ERR_WORKFLOW_ROLLBACK_FAILED";
}

/// <summary>
/// Error categories for grouping and filtering.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ErrorCategory
{
    Unknown,
    Validation,
    NotFound,
    Authentication,
    Authorization,
    Conflict,
    Logic,
    Internal,
    Timeout,
    Cancellation,
    RateLimit,
    External,
    Resource,
    CircuitBreaker,
    Llm,
    Plugin,
    Security
}
