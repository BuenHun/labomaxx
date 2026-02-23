using LaboMax.Shared;
using LaboMax.Shared.Interfaces;
using LaboMax.Shared.Models;
using Microsoft.Extensions.Logging;

namespace LaboMax.Core.Security;

/// <summary>
/// Specialized audit logger for security-critical operations.
/// </summary>
/// <remarks>
/// Architecture: Wraps the standard audit log with security-specific event types
/// and automatic categorization of security-relevant operations.
/// </remarks>
public sealed class SecurityAuditLogger : ISecurityAuditLogger
{
    private readonly ILogger<SecurityAuditLogger> _logger;
    private readonly IAuditLog _auditLog;

    public SecurityAuditLogger(
        ILogger<SecurityAuditLogger> logger,
        IAuditLog auditLog)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _auditLog = auditLog ?? throw new ArgumentNullException(nameof(auditLog));
    }

    /// <summary>
    /// Log successful authentication attempt.
    /// </summary>
    public async Task<Result<Unit>> LogAuthenticationSuccessAsync(
        string componentId,
        string authMethod,
        string? sourceIp = null,
        CancellationToken ct = default)
    {
        var auditEvent = new AuditEvent
        {
            Id = Guid.NewGuid(),
            EventType = AuditEventType.Security,
            Severity = AuditSeverity.Info,
            Source = "SecurityAuditLogger",
            Description = $"Authentication successful for component '{componentId}' using {authMethod}",
            IsSuccess = true,
            Timestamp = DateTimeOffset.UtcNow,
            Metadata = new Dictionary<string, object>
            {
                ["component_id"] = componentId,
                ["auth_method"] = authMethod,
                ["event_category"] = "authentication",
                ["source_ip"] = sourceIp ?? "unknown"
            }
        };

        _logger.LogInformation("Authentication success: {ComponentId} via {AuthMethod}", componentId, authMethod);
        return await _auditLog.LogAsync(auditEvent, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Log failed authentication attempt.
    /// </summary>
    public async Task<Result<Unit>> LogAuthenticationFailureAsync(
        string componentId,
        string authMethod,
        string reason,
        string? sourceIp = null,
        CancellationToken ct = default)
    {
        var auditEvent = new AuditEvent
        {
            Id = Guid.NewGuid(),
            EventType = AuditEventType.Security,
            Severity = AuditSeverity.Warning,
            Source = "SecurityAuditLogger",
            Description = $"Authentication failed for component '{componentId}': {reason}",
            IsSuccess = false,
            ErrorCode = "AUTH_FAILED",
            ErrorMessage = reason,
            Timestamp = DateTimeOffset.UtcNow,
            Metadata = new Dictionary<string, object>
            {
                ["component_id"] = componentId,
                ["auth_method"] = authMethod,
                ["event_category"] = "authentication",
                ["failure_reason"] = reason,
                ["source_ip"] = sourceIp ?? "unknown"
            }
        };

        _logger.LogWarning("Authentication failure: {ComponentId} via {AuthMethod} - {Reason}",
            componentId, authMethod, reason);
        return await _auditLog.LogAsync(auditEvent, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Log authorization check result.
    /// </summary>
    public async Task<Result<Unit>> LogAuthorizationAsync(
        string componentId,
        string action,
        string resource,
        bool granted,
        string? reason = null,
        CancellationToken ct = default)
    {
        var severity = granted ? AuditSeverity.Info : AuditSeverity.Warning;
        var description = granted
            ? $"Authorization granted: {componentId} -> {action}:{resource}"
            : $"Authorization denied: {componentId} -> {action}:{resource}";

        var auditEvent = new AuditEvent
        {
            Id = Guid.NewGuid(),
            EventType = AuditEventType.Security,
            Severity = severity,
            Source = "SecurityAuditLogger",
            Description = description,
            IsSuccess = granted,
            ErrorCode = granted ? null : "PERMISSION_DENIED",
            ErrorMessage = reason,
            Timestamp = DateTimeOffset.UtcNow,
            Metadata = new Dictionary<string, object>
            {
                ["component_id"] = componentId,
                ["action"] = action,
                ["resource"] = resource,
                ["event_category"] = "authorization",
                ["decision"] = granted ? "granted" : "denied"
            }
        };

        if (granted)
        {
            _logger.LogDebug("Authorization granted: {ComponentId} -> {Action}:{Resource}",
                componentId, action, resource);
        }
        else
        {
            _logger.LogWarning("Authorization denied: {ComponentId} -> {Action}:{Resource} - {Reason}",
                componentId, action, resource, reason);
        }

        return await _auditLog.LogAsync(auditEvent, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Log prompt injection detection.
    /// </summary>
    public async Task<Result<Unit>> LogPromptInjectionDetectedAsync(
        string input,
        string pattern,
        string? traceId = null,
        CancellationToken ct = default)
    {
        // Truncate input for logging (don't log full potentially malicious content)
        var truncatedInput = input.Length > 200
            ? input[..200] + "..."
            : input;

        var auditEvent = new AuditEvent
        {
            Id = Guid.NewGuid(),
            EventType = AuditEventType.Security,
            Severity = AuditSeverity.Warning,
            Source = "LlmFirewall",
            Description = $"Prompt injection attempt detected",
            IsSuccess = false,
            ErrorCode = "PROMPT_INJECTION_DETECTED",
            TraceId = traceId,
            Timestamp = DateTimeOffset.UtcNow,
            Metadata = new Dictionary<string, object>
            {
                ["event_category"] = "llm_security",
                ["pattern_matched"] = pattern,
                ["input_preview"] = truncatedInput
            }
        };

        _logger.LogWarning("Prompt injection detected. Pattern: {Pattern}", pattern);
        return await _auditLog.LogAsync(auditEvent, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Log harmful output detection.
    /// </summary>
    public async Task<Result<Unit>> LogHarmfulOutputDetectedAsync(
        string pattern,
        string? traceId = null,
        CancellationToken ct = default)
    {
        var auditEvent = new AuditEvent
        {
            Id = Guid.NewGuid(),
            EventType = AuditEventType.Security,
            Severity = AuditSeverity.Warning,
            Source = "LlmFirewall",
            Description = $"Harmful output detected and blocked",
            IsSuccess = false,
            ErrorCode = "HARMFUL_OUTPUT_DETECTED",
            TraceId = traceId,
            Timestamp = DateTimeOffset.UtcNow,
            Metadata = new Dictionary<string, object>
            {
                ["event_category"] = "llm_security",
                ["pattern_matched"] = pattern
            }
        };

        _logger.LogWarning("Harmful output detected. Pattern: {Pattern}", pattern);
        return await _auditLog.LogAsync(auditEvent, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Log safety budget consumption.
    /// </summary>
    public async Task<Result<Unit>> LogSafetyBudgetUsageAsync(
        RiskLevel riskLevel,
        int amount,
        string reason,
        int remainingBudget,
        CancellationToken ct = default)
    {
        var auditEvent = new AuditEvent
        {
            Id = Guid.NewGuid(),
            EventType = AuditEventType.Security,
            Severity = AuditSeverity.Info,
            Source = "SafetyBudget",
            Description = $"Safety budget consumed: {amount} units at {riskLevel} risk level",
            IsSuccess = true,
            Timestamp = DateTimeOffset.UtcNow,
            Metadata = new Dictionary<string, object>
            {
                ["event_category"] = "safety_budget",
                ["risk_level"] = riskLevel.ToString(),
                ["amount"] = amount.ToString(),
                ["reason"] = reason,
                ["remaining"] = remainingBudget.ToString()
            }
        };

        _logger.LogInformation("Safety budget consumed: {Amount} at {RiskLevel} risk, {Remaining} remaining",
            amount, riskLevel, remainingBudget);
        return await _auditLog.LogAsync(auditEvent, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Log safety budget exceeded.
    /// </summary>
    public async Task<Result<Unit>> LogSafetyBudgetExceededAsync(
        RiskLevel riskLevel,
        int requested,
        int available,
        string reason,
        CancellationToken ct = default)
    {
        var auditEvent = new AuditEvent
        {
            Id = Guid.NewGuid(),
            EventType = AuditEventType.Security,
            Severity = AuditSeverity.Warning,
            Source = "SafetyBudget",
            Description = $"Safety budget exceeded: requested {requested}, available {available}",
            IsSuccess = false,
            ErrorCode = "SAFETY_BUDGET_EXCEEDED",
            Timestamp = DateTimeOffset.UtcNow,
            Metadata = new Dictionary<string, object>
            {
                ["event_category"] = "safety_budget",
                ["risk_level"] = riskLevel.ToString(),
                ["requested"] = requested.ToString(),
                ["available"] = available.ToString(),
                ["reason"] = reason
            }
        };

        _logger.LogWarning("Safety budget exceeded: {Requested} requested, {Available} available at {RiskLevel} risk",
            requested, available, riskLevel);
        return await _auditLog.LogAsync(auditEvent, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Log secrets access.
    /// </summary>
    public async Task<Result<Unit>> LogSecretsAccessAsync(
        string secretKey,
        string accessor,
        bool success,
        string? reason = null,
        CancellationToken ct = default)
    {
        var severity = success ? AuditSeverity.Info : AuditSeverity.Warning;

        var auditEvent = new AuditEvent
        {
            Id = Guid.NewGuid(),
            EventType = AuditEventType.Security,
            Severity = severity,
            Source = "SecretsManager",
            Description = success
                ? $"Secret '{secretKey}' accessed by {accessor}"
                : $"Failed to access secret '{secretKey}' by {accessor}",
            IsSuccess = success,
            ErrorCode = success ? null : "SECRET_ACCESS_FAILED",
            ErrorMessage = reason,
            Timestamp = DateTimeOffset.UtcNow,
            Metadata = new Dictionary<string, object>
            {
                ["event_category"] = "secrets",
                ["secret_key"] = secretKey,
                ["accessor"] = accessor
            }
        };

        if (success)
        {
            _logger.LogDebug("Secret accessed: {SecretKey} by {Accessor}", secretKey, accessor);
        }
        else
        {
            _logger.LogWarning("Secret access failed: {SecretKey} by {Accessor} - {Reason}",
                secretKey, accessor, reason);
        }

        return await _auditLog.LogAsync(auditEvent, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Log high-risk operation execution.
    /// </summary>
    public async Task<Result<Unit>> LogHighRiskOperationAsync(
        string operationType,
        string description,
        RiskLevel riskLevel,
        string? componentId = null,
        string? pluginId = null,
        string? actionName = null,
        JobId? jobId = null,
        CancellationToken ct = default)
    {
        var severity = riskLevel switch
        {
            RiskLevel.Critical => AuditSeverity.Critical,
            RiskLevel.HighRisk => AuditSeverity.Warning,
            _ => AuditSeverity.Info
        };

        var auditEvent = new AuditEvent
        {
            Id = Guid.NewGuid(),
            EventType = AuditEventType.Security,
            Severity = severity,
            Source = "SecurityAuditLogger",
            Description = $"High-risk operation: {operationType} - {description}",
            IsSuccess = true,
            PluginId = pluginId,
            ActionName = actionName,
            JobId = jobId,
            Timestamp = DateTimeOffset.UtcNow,
            Metadata = new Dictionary<string, object>
            {
                ["event_category"] = "high_risk_operation",
                ["operation_type"] = operationType,
                ["risk_level"] = riskLevel.ToString(),
                ["component_id"] = componentId ?? "unknown"
            }
        };

        _logger.LogWarning("High-risk operation: {OperationType} at {RiskLevel} risk - {Description}",
            operationType, riskLevel, description);
        return await _auditLog.LogAsync(auditEvent, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Log circuit breaker state change.
    /// </summary>
    public async Task<Result<Unit>> LogCircuitBreakerStateChangeAsync(
        string resourceId,
        CircuitState previousState,
        CircuitState newState,
        int failureCount,
        CancellationToken ct = default)
    {
        var severity = newState == CircuitState.Open
            ? AuditSeverity.Warning
            : AuditSeverity.Info;

        var auditEvent = new AuditEvent
        {
            Id = Guid.NewGuid(),
            EventType = AuditEventType.System,
            Severity = severity,
            Source = "HealthMonitor",
            Description = $"Circuit breaker state change: {resourceId} {previousState} -> {newState}",
            IsSuccess = true,
            Timestamp = DateTimeOffset.UtcNow,
            Metadata = new Dictionary<string, object>
            {
                ["event_category"] = "circuit_breaker",
                ["resource_id"] = resourceId,
                ["previous_state"] = previousState.ToString(),
                ["new_state"] = newState.ToString(),
                ["failure_count"] = failureCount.ToString()
            }
        };

        _logger.LogInformation("Circuit breaker: {ResourceId} changed from {PreviousState} to {NewState}",
            resourceId, previousState, newState);
        return await _auditLog.LogAsync(auditEvent, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Log plugin sandbox violation.
    /// </summary>
    public async Task<Result<Unit>> LogPluginSandboxViolationAsync(
        string pluginId,
        string violationType,
        string details,
        CancellationToken ct = default)
    {
        var auditEvent = new AuditEvent
        {
            Id = Guid.NewGuid(),
            EventType = AuditEventType.Security,
            Severity = AuditSeverity.Error,
            Source = "PluginHost",
            Description = $"Plugin sandbox violation: {pluginId} - {violationType}",
            IsSuccess = false,
            ErrorCode = "SANDBOX_VIOLATION",
            ErrorMessage = details,
            PluginId = pluginId,
            Timestamp = DateTimeOffset.UtcNow,
            Metadata = new Dictionary<string, object>
            {
                ["event_category"] = "plugin_security",
                ["violation_type"] = violationType,
                ["details"] = details
            }
        };

        _logger.LogError("Plugin sandbox violation: {PluginId} - {ViolationType}: {Details}",
            pluginId, violationType, details);
        return await _auditLog.LogAsync(auditEvent, ct).ConfigureAwait(false);
    }
}

/// <summary>
/// Interface for security audit logging.
/// </summary>
public interface ISecurityAuditLogger
{
    Task<Result<Unit>> LogAuthenticationSuccessAsync(
        string componentId, string authMethod, string? sourceIp = null, CancellationToken ct = default);

    Task<Result<Unit>> LogAuthenticationFailureAsync(
        string componentId, string authMethod, string reason, string? sourceIp = null, CancellationToken ct = default);

    Task<Result<Unit>> LogAuthorizationAsync(
        string componentId, string action, string resource, bool granted, string? reason = null, CancellationToken ct = default);

    Task<Result<Unit>> LogPromptInjectionDetectedAsync(
        string input, string pattern, string? traceId = null, CancellationToken ct = default);

    Task<Result<Unit>> LogHarmfulOutputDetectedAsync(
        string pattern, string? traceId = null, CancellationToken ct = default);

    Task<Result<Unit>> LogSafetyBudgetUsageAsync(
        RiskLevel riskLevel, int amount, string reason, int remainingBudget, CancellationToken ct = default);

    Task<Result<Unit>> LogSafetyBudgetExceededAsync(
        RiskLevel riskLevel, int requested, int available, string reason, CancellationToken ct = default);

    Task<Result<Unit>> LogSecretsAccessAsync(
        string secretKey, string accessor, bool success, string? reason = null, CancellationToken ct = default);

    Task<Result<Unit>> LogHighRiskOperationAsync(
        string operationType, string description, RiskLevel riskLevel,
        string? componentId = null, string? pluginId = null, string? actionName = null,
        JobId? jobId = null, CancellationToken ct = default);

    Task<Result<Unit>> LogCircuitBreakerStateChangeAsync(
        string resourceId, CircuitState previousState, CircuitState newState, int failureCount, CancellationToken ct = default);

    Task<Result<Unit>> LogPluginSandboxViolationAsync(
        string pluginId, string violationType, string details, CancellationToken ct = default);
}
