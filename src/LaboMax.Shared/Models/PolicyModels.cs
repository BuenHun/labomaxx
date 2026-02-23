using LaboMax.Shared.Interfaces;

namespace LaboMax.Shared.Models;

/// <summary>
/// Policy decision result.
/// </summary>
public sealed record PolicyDecision
{
    public required bool IsAllowed { get; init; }
    public required string PolicyName { get; init; }
    public string? Reason { get; init; }
    public bool RequiresApproval { get; init; }
    public RiskLevel RiskLevel { get; init; }
}

/// <summary>
/// Policy information.
/// </summary>
public sealed record PolicyInfo
{
    public required string Name { get; init; }
    public required string Description { get; init; }
    public required int Priority { get; init; }
    public required bool IsEnabled { get; init; }
}

/// <summary>
/// Policy evaluation context.
/// </summary>
public sealed class PolicyContext
{
    public required ActionInput Action { get; init; }
    public IExecutionContext? ExecutionContext { get; init; }
    public required DateTimeOffset EvaluatedAt { get; init; }
}

/// <summary>
/// Policy evaluation result.
/// </summary>
public sealed class PolicyEvaluation
{
    public required PolicyResult Decision { get; init; }
    public string? Reason { get; init; }
    public RiskLevel AssessedRisk { get; init; } = RiskLevel.Low;
}

/// <summary>
/// Policy result enum.
/// </summary>
public enum PolicyResult
{
    Continue,
    Allow,
    Deny,
    RequireApproval
}
