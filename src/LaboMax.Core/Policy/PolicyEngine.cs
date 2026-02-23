using LaboMax.Core.Security;
using LaboMax.Shared;
using LaboMax.Shared.Interfaces;
using LaboMax.Shared.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Text.RegularExpressions;
using Telemetry = LaboMax.Shared.Telemetry;

namespace LaboMax.Core.Policy;

/// <summary>
/// Policy engine for action authorization.
/// </summary>
/// <remarks>
/// Architecture: Evaluates policies against actions before execution.
/// Implements risk-based authorization with safety budget integration.
/// Thread Safety: Thread-safe.
/// </remarks>
public sealed class PolicyEngine : IPolicyEngine
{
    private readonly ILogger<PolicyEngine> _logger;
    private readonly PolicyOptions _options;
    private readonly ISafetyBudgetManager _safetyBudget;
    private readonly List<IPolicy> _policies = [];
    private readonly SemaphoreSlim _policyLock = new(1, 1);

    public PolicyEngine(
        ILogger<PolicyEngine> logger,
        IOptions<PolicyOptions> options,
        ISafetyBudgetManager safetyBudget)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
        _safetyBudget = safetyBudget ?? throw new ArgumentNullException(nameof(safetyBudget));

        InitializeDefaultPolicies();
    }

    private void InitializeDefaultPolicies()
    {
        // Add built-in policies
        _policies.Add(new BlockListPolicy(_options.BlockedActions));
        _policies.Add(new AllowListPolicy(_options.AllowedActions));
        _policies.Add(new RiskLevelPolicy(_options.MaxAutoApproveRisk));
        _policies.Add(new RateLimitPolicy(_options.RateLimits));
    }

    /// <inheritdoc />
    public async Task<Result<PolicyDecision>> EvaluateAsync(
        ActionInput action,
        IExecutionContext context,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(action);

        using var activity = Telemetry.StartActivity("PolicyEngine.Evaluate");
        activity?.SetTag("plugin.id", action.ActionName);
        activity?.SetTag("action.name", action.ActionName);

        var policyContext = new PolicyContext
        {
            Action = action,
            ExecutionContext = context,
            EvaluatedAt = DateTimeOffset.UtcNow
        };

        await _policyLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            foreach (var policy in _policies.OrderBy(p => p.Priority))
            {
                var result = await policy.EvaluateAsync(policyContext, ct).ConfigureAwait(false);

                if (result.Decision != PolicyResult.Continue)
                {
                    var decision = new PolicyDecision
                    {
                        IsAllowed = result.Decision == PolicyResult.Allow,
                        PolicyName = policy.Name,
                        Reason = result.Reason,
                        RequiresApproval = result.Decision == PolicyResult.RequireApproval,
                        RiskLevel = result.AssessedRisk
                    };

                    LogDecision(action, decision);
                    return decision;
                }
            }

            // All policies passed, check safety budget
            var riskLevel = DetermineRiskLevel(action);
            var budgetResult = await _safetyBudget.RequestBudgetAsync(
                riskLevel,
                GetBudgetCost(riskLevel),
                $"{action.ActionName}:{action.ActionName}",
                ct).ConfigureAwait(false);

            if (budgetResult.IsFailure)
            {
                return new PolicyDecision
                {
                    IsAllowed = false,
                    PolicyName = "SafetyBudget",
                    Reason = budgetResult.Error.Message,
                    RequiresApproval = true,
                    RiskLevel = riskLevel
                };
            }

            return new PolicyDecision
            {
                IsAllowed = true,
                PolicyName = "Default",
                Reason = "All policies passed",
                RiskLevel = riskLevel
            };
        }
        finally
        {
            _policyLock.Release();
        }
    }

    /// <inheritdoc />
    public Task<Result<Unit>> RegisterPolicyAsync(
        IPolicy policy,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(policy);

        _policies.Add(policy);
        _logger.LogInformation("Registered policy: {PolicyName}", policy.Name);

        return Task.FromResult(Result.Success());
    }

    /// <inheritdoc />
    public Task<Result<IReadOnlyList<PolicyInfo>>> ListPoliciesAsync(
        CancellationToken ct = default)
    {
        var policies = _policies.Select(p => new PolicyInfo
        {
            Name = p.Name,
            Description = p.Description,
            Priority = p.Priority,
            IsEnabled = true
        }).ToList();

        return Task.FromResult(Result.Success<IReadOnlyList<PolicyInfo>>(policies));
    }

    private void LogDecision(ActionInput action, PolicyDecision decision)
    {
        if (decision.IsAllowed)
        {
            _logger.LogDebug(
                "Policy allowed: {Plugin}.{Action} by {Policy}",
                action.ActionName,
                action.ActionName,
                decision.PolicyName);
        }
        else
        {
            _logger.LogWarning(
                "Policy denied: {Plugin}.{Action} by {Policy}: {Reason}",
                action.ActionName,
                action.ActionName,
                decision.PolicyName,
                decision.Reason);

            Telemetry.PolicyDenials.Add(1,
                new KeyValuePair<string, object?>("policy", decision.PolicyName),
                new KeyValuePair<string, object?>("plugin", action.ActionName));
        }
    }

    private static RiskLevel DetermineRiskLevel(ActionInput action)
    {
        // Heuristics for risk level based on action name
        var actionLower = action.ActionName.ToLowerInvariant();

        if (actionLower.Contains("delete") || actionLower.Contains("drop") ||
            actionLower.Contains("remove") || actionLower.Contains("destroy"))
        {
            return RiskLevel.High;
        }

        if (actionLower.Contains("create") || actionLower.Contains("update") ||
            actionLower.Contains("write") || actionLower.Contains("send"))
        {
            return RiskLevel.Medium;
        }

        if (actionLower.Contains("read") || actionLower.Contains("get") ||
            actionLower.Contains("list") || actionLower.Contains("fetch"))
        {
            return RiskLevel.Low;
        }

        return RiskLevel.Medium;
    }

    private static int GetBudgetCost(RiskLevel level)
    {
        return level switch
        {
            RiskLevel.Low => 1,
            RiskLevel.Medium => 5,
            RiskLevel.High => 25,
            RiskLevel.Critical => 100,
            _ => 1
        };
    }
}

/// <summary>
/// Block list policy - denies specific actions.
/// </summary>
public sealed class BlockListPolicy : IPolicy
{
    private readonly HashSet<string> _blockedActions;

    public string Name => "BlockList";
    public string Description => "Blocks explicitly prohibited actions";
    public int Priority => 0; // Highest priority

    public BlockListPolicy(IEnumerable<string>? blockedActions)
    {
        _blockedActions = new HashSet<string>(
            blockedActions ?? [],
            StringComparer.OrdinalIgnoreCase);
    }

    public Task<PolicyEvaluation> EvaluateAsync(PolicyContext context, CancellationToken ct = default)
    {
        var actionKey = $"{context.Action.ActionName}.{context.Action.ActionName}";

        if (_blockedActions.Contains(actionKey) ||
            _blockedActions.Contains(context.Action.ActionName))
        {
            return Task.FromResult(new PolicyEvaluation
            {
                Decision = PolicyResult.Deny,
                Reason = $"Action '{actionKey}' is blocked by policy"
            });
        }

        return Task.FromResult(new PolicyEvaluation { Decision = PolicyResult.Continue });
    }
}

/// <summary>
/// Allow list policy - only allows specific actions when enabled.
/// </summary>
public sealed class AllowListPolicy : IPolicy
{
    private readonly HashSet<string> _allowedActions;

    public string Name => "AllowList";
    public string Description => "Only allows explicitly permitted actions";
    public int Priority => 1;

    public AllowListPolicy(IEnumerable<string>? allowedActions)
    {
        _allowedActions = new HashSet<string>(
            allowedActions ?? [],
            StringComparer.OrdinalIgnoreCase);
    }

    public Task<PolicyEvaluation> EvaluateAsync(PolicyContext context, CancellationToken ct = default)
    {
        // If allow list is empty, allow all (not enabled)
        if (_allowedActions.Count == 0)
        {
            return Task.FromResult(new PolicyEvaluation { Decision = PolicyResult.Continue });
        }

        var actionKey = $"{context.Action.ActionName}.{context.Action.ActionName}";

        if (_allowedActions.Contains(actionKey) ||
            _allowedActions.Contains(context.Action.ActionName) ||
            _allowedActions.Contains($"{context.Action.ActionName}.*"))
        {
            return Task.FromResult(new PolicyEvaluation { Decision = PolicyResult.Continue });
        }

        return Task.FromResult(new PolicyEvaluation
        {
            Decision = PolicyResult.Deny,
            Reason = $"Action '{actionKey}' is not in the allow list"
        });
    }
}

/// <summary>
/// Risk level policy - requires approval for high-risk actions.
/// </summary>
public sealed class RiskLevelPolicy : IPolicy
{
    private readonly RiskLevel _maxAutoApprove;

    public string Name => "RiskLevel";
    public string Description => "Requires approval for high-risk actions";
    public int Priority => 10;

    public RiskLevelPolicy(RiskLevel maxAutoApprove)
    {
        _maxAutoApprove = maxAutoApprove;
    }

    public Task<PolicyEvaluation> EvaluateAsync(PolicyContext context, CancellationToken ct = default)
    {
        var actionRisk = AssessRisk(context.Action);

        if (actionRisk > _maxAutoApprove)
        {
            return Task.FromResult(new PolicyEvaluation
            {
                Decision = PolicyResult.RequireApproval,
                Reason = $"Action risk level ({actionRisk}) exceeds auto-approve threshold ({_maxAutoApprove})",
                AssessedRisk = actionRisk
            });
        }

        return Task.FromResult(new PolicyEvaluation
        {
            Decision = PolicyResult.Continue,
            AssessedRisk = actionRisk
        });
    }

    private static RiskLevel AssessRisk(ActionInput action)
    {
        var actionLower = action.ActionName.ToLowerInvariant();

        // Critical actions
        if (actionLower.Contains("format") || actionLower.Contains("wipe") ||
            Regex.IsMatch(actionLower, @"delete.*all|drop.*database"))
        {
            return RiskLevel.Critical;
        }

        // High risk actions
        if (actionLower.Contains("delete") || actionLower.Contains("remove") ||
            actionLower.Contains("run_command") || actionLower.Contains("execute"))
        {
            return RiskLevel.High;
        }

        // Medium risk actions
        if (actionLower.Contains("write") || actionLower.Contains("create") ||
            actionLower.Contains("update") || actionLower.Contains("send"))
        {
            return RiskLevel.Medium;
        }

        return RiskLevel.Low;
    }
}

/// <summary>
/// Rate limit policy - limits action frequency.
/// </summary>
public sealed class RateLimitPolicy : IPolicy
{
    private readonly Dictionary<string, RateLimitConfig> _limits;
    private readonly Dictionary<string, List<DateTimeOffset>> _requests = new();
    private readonly object _lock = new();

    public string Name => "RateLimit";
    public string Description => "Limits action frequency";
    public int Priority => 5;

    public RateLimitPolicy(Dictionary<string, RateLimitConfig>? limits)
    {
        _limits = limits ?? new Dictionary<string, RateLimitConfig>();
    }

    public Task<PolicyEvaluation> EvaluateAsync(PolicyContext context, CancellationToken ct = default)
    {
        var actionKey = $"{context.Action.ActionName}.{context.Action.ActionName}";

        // Check for specific action limit, then plugin limit, then default
        if (!_limits.TryGetValue(actionKey, out var limit) &&
            !_limits.TryGetValue(context.Action.ActionName, out limit) &&
            !_limits.TryGetValue("*", out limit))
        {
            return Task.FromResult(new PolicyEvaluation { Decision = PolicyResult.Continue });
        }

        lock (_lock)
        {
            var now = DateTimeOffset.UtcNow;
            var windowStart = now.Subtract(limit.Window);

            if (!_requests.TryGetValue(actionKey, out var requests))
            {
                requests = [];
                _requests[actionKey] = requests;
            }

            // Clean up old requests
            requests.RemoveAll(r => r < windowStart);

            if (requests.Count >= limit.MaxRequests)
            {
                return Task.FromResult(new PolicyEvaluation
                {
                    Decision = PolicyResult.Deny,
                    Reason = $"Rate limit exceeded: {requests.Count}/{limit.MaxRequests} requests in {limit.Window}"
                });
            }

            requests.Add(now);
        }

        return Task.FromResult(new PolicyEvaluation { Decision = PolicyResult.Continue });
    }
}

/// <summary>
/// Rate limit configuration.
/// </summary>
public sealed class RateLimitConfig
{
    public int MaxRequests { get; set; } = 100;
    public TimeSpan Window { get; set; } = TimeSpan.FromMinutes(1);
}

/// <summary>
/// Policy configuration options.
/// </summary>
public sealed class PolicyOptions
{
    public List<string> BlockedActions { get; set; } = [];
    public List<string> AllowedActions { get; set; } = [];
    public RiskLevel MaxAutoApproveRisk { get; set; } = RiskLevel.Medium;
    public Dictionary<string, RateLimitConfig> RateLimits { get; set; } = new();
}
