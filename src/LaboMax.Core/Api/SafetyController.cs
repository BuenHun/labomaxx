using LaboMax.Shared;
using LaboMax.Shared.Interfaces;
using LaboMax.Shared.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace LaboMax.Core.Api;

/// <summary>
/// API controller for safety budget and approval operations.
/// </summary>
[ApiController]
[Route("api/v1/[controller]")]
[Authorize]
[Produces("application/json")]
public sealed class SafetyController : ControllerBase
{
    private readonly ISafetyBudget _safetyBudget;
    private readonly IApprovalService _approvalService;
    private readonly ILogger<SafetyController> _logger;

    public SafetyController(
        ISafetyBudget safetyBudget,
        IApprovalService approvalService,
        ILogger<SafetyController> logger)
    {
        _safetyBudget = safetyBudget;
        _approvalService = approvalService;
        _logger = logger;
    }

    #region Safety Budget

    /// <summary>
    /// Get current safety budget status.
    /// </summary>
    /// <param name="ct">Cancellation token</param>
    /// <returns>Safety budget status</returns>
    [HttpGet("budget")]
    [ProducesResponseType(typeof(SafetyBudgetStatus), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetBudgetStatus(CancellationToken ct = default)
    {
        var status = await _safetyBudget.GetStatusAsync(ct);
        return Ok(status);
    }

    /// <summary>
    /// Get budget for a specific resource.
    /// </summary>
    /// <param name="resourceId">Resource identifier</param>
    /// <param name="ct">Cancellation token</param>
    /// <returns>Resource budget</returns>
    [HttpGet("budget/resources/{resourceId}")]
    [ProducesResponseType(typeof(ResourceBudget), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetResourceBudget(string resourceId, CancellationToken ct = default)
    {
        var result = await _safetyBudget.GetResourceBudgetAsync(resourceId, ct);

        if (result.IsFailure)
            return NotFound(CreateProblemDetails("NOT_FOUND", $"Resource '{resourceId}' not found"));

        return Ok(result.Value);
    }

    /// <summary>
    /// Update budget limits for a resource.
    /// </summary>
    /// <param name="resourceId">Resource identifier</param>
    /// <param name="request">Budget update request</param>
    /// <param name="ct">Cancellation token</param>
    /// <returns>Updated resource budget</returns>
    [HttpPut("budget/resources/{resourceId}")]
    [ProducesResponseType(typeof(ResourceBudget), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> UpdateResourceBudget(
        string resourceId,
        [FromBody] UpdateBudgetRequest request,
        CancellationToken ct = default)
    {
        var limits = new BudgetLimits
        {
            MaxOperationsPerHour = request.MaxOperationsPerHour,
            MaxCostPerHour = request.MaxCostPerHour,
            MaxRiskScore = request.MaxRiskScore
        };

        var result = await _safetyBudget.UpdateLimitsAsync(resourceId, limits, ct);

        if (result.IsFailure)
            return BadRequest(CreateProblemDetails(result.Error.Code, result.Error.Message));

        _logger.LogInformation("Budget updated for resource: {ResourceId}", resourceId);

        return Ok(result.Value);
    }

    /// <summary>
    /// Request budget allocation for an operation.
    /// </summary>
    /// <param name="request">Budget request</param>
    /// <param name="ct">Cancellation token</param>
    /// <returns>Budget allocation result</returns>
    [HttpPost("budget/request")]
    [ProducesResponseType(typeof(BudgetAllocation), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> RequestBudget(
        [FromBody] BudgetAllocationRequest request,
        CancellationToken ct = default)
    {
        var result = await _safetyBudget.RequestAllocationAsync(
            request.ResourceId,
            request.OperationType,
            request.EstimatedCost,
            request.RiskScore,
            ct);

        if (result.IsFailure)
        {
            var statusCode = result.Error.Code == "BUDGET_EXCEEDED"
                ? StatusCodes.Status429TooManyRequests
                : StatusCodes.Status400BadRequest;

            return StatusCode(statusCode, CreateProblemDetails(result.Error.Code, result.Error.Message));
        }

        return Ok(result.Value);
    }

    /// <summary>
    /// Release a budget allocation.
    /// </summary>
    /// <param name="allocationId">Allocation ID</param>
    /// <param name="request">Release request</param>
    /// <param name="ct">Cancellation token</param>
    /// <returns>No content on success</returns>
    [HttpPost("budget/allocations/{allocationId}/release")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ReleaseBudget(
        Guid allocationId,
        [FromBody] ReleaseBudgetRequest request,
        CancellationToken ct = default)
    {
        var result = await _safetyBudget.ReleaseAllocationAsync(
            allocationId,
            request.ActualCost,
            request.Success,
            ct);

        if (result.IsFailure)
            return NotFound(CreateProblemDetails("NOT_FOUND", $"Allocation '{allocationId}' not found"));

        return NoContent();
    }

    #endregion

    #region Approvals

    /// <summary>
    /// List pending approvals.
    /// </summary>
    /// <param name="jobId">Filter by job ID</param>
    /// <param name="ct">Cancellation token</param>
    /// <returns>List of pending approvals</returns>
    [HttpGet("approvals")]
    [ProducesResponseType(typeof(ApprovalListResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> ListPendingApprovals(
        [FromQuery] Guid? jobId = null,
        CancellationToken ct = default)
    {
        var approvals = await _approvalService.GetPendingApprovalsAsync(
            jobId.HasValue ? new JobId(jobId.Value) : null,
            ct);

        var response = new ApprovalListResponse
        {
            Items = approvals,
            TotalCount = approvals.Count
        };

        return Ok(response);
    }

    /// <summary>
    /// Get an approval request by ID.
    /// </summary>
    /// <param name="approvalId">Approval ID</param>
    /// <param name="ct">Cancellation token</param>
    /// <returns>Approval request details</returns>
    [HttpGet("approvals/{approvalId}")]
    [ProducesResponseType(typeof(ApprovalRequest), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetApproval(Guid approvalId, CancellationToken ct = default)
    {
        var result = await _approvalService.GetApprovalAsync(approvalId, ct);

        if (result.IsFailure)
            return NotFound(CreateProblemDetails("NOT_FOUND", $"Approval '{approvalId}' not found"));

        return Ok(result.Value);
    }

    /// <summary>
    /// Approve a pending request.
    /// </summary>
    /// <param name="approvalId">Approval ID</param>
    /// <param name="request">Approval decision</param>
    /// <param name="ct">Cancellation token</param>
    /// <returns>Approval token</returns>
    [HttpPost("approvals/{approvalId}/approve")]
    [ProducesResponseType(typeof(ApprovalDecisionResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Approve(
        Guid approvalId,
        [FromBody] ApproveRequest request,
        CancellationToken ct = default)
    {
        var userId = User.FindFirst("sub")?.Value ?? "system";

        var result = await _approvalService.ApproveAsync(
            approvalId,
            userId,
            request.Comment,
            ct);

        if (result.IsFailure)
        {
            var statusCode = result.Error.Code switch
            {
                "NOT_FOUND" => StatusCodes.Status404NotFound,
                "ALREADY_DECIDED" => StatusCodes.Status409Conflict,
                _ => StatusCodes.Status400BadRequest
            };

            return StatusCode(statusCode, CreateProblemDetails(result.Error.Code, result.Error.Message));
        }

        _logger.LogInformation("Approval granted: {ApprovalId} by {UserId}", approvalId, userId);

        return Ok(result.Value);
    }

    /// <summary>
    /// Reject a pending request.
    /// </summary>
    /// <param name="approvalId">Approval ID</param>
    /// <param name="request">Rejection decision</param>
    /// <param name="ct">Cancellation token</param>
    /// <returns>No content on success</returns>
    [HttpPost("approvals/{approvalId}/reject")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Reject(
        Guid approvalId,
        [FromBody] RejectRequest request,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Reason))
            return BadRequest(CreateProblemDetails("VALIDATION_ERROR", "Rejection reason is required"));

        var userId = User.FindFirst("sub")?.Value ?? "system";

        var result = await _approvalService.RejectAsync(
            approvalId,
            userId,
            request.Reason,
            ct);

        if (result.IsFailure)
        {
            var statusCode = result.Error.Code switch
            {
                "NOT_FOUND" => StatusCodes.Status404NotFound,
                "ALREADY_DECIDED" => StatusCodes.Status409Conflict,
                _ => StatusCodes.Status400BadRequest
            };

            return StatusCode(statusCode, CreateProblemDetails(result.Error.Code, result.Error.Message));
        }

        _logger.LogInformation("Approval rejected: {ApprovalId} by {UserId}", approvalId, userId);

        return NoContent();
    }

    /// <summary>
    /// Get approval history for a job.
    /// </summary>
    /// <param name="jobId">Job ID</param>
    /// <param name="ct">Cancellation token</param>
    /// <returns>List of approval requests</returns>
    [HttpGet("approvals/history")]
    [ProducesResponseType(typeof(ApprovalListResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetApprovalHistory(
        [FromQuery] Guid jobId,
        CancellationToken ct = default)
    {
        var approvals = await _approvalService.GetHistoryAsync(new JobId(jobId), ct);

        var response = new ApprovalListResponse
        {
            Items = approvals,
            TotalCount = approvals.Count
        };

        return Ok(response);
    }

    #endregion

    #region Risk Assessment

    /// <summary>
    /// Assess risk for an action.
    /// </summary>
    /// <param name="request">Risk assessment request</param>
    /// <param name="ct">Cancellation token</param>
    /// <returns>Risk assessment result</returns>
    [HttpPost("assess-risk")]
    [ProducesResponseType(typeof(RiskAssessment), StatusCodes.Status200OK)]
    public async Task<IActionResult> AssessRisk(
        [FromBody] RiskAssessmentRequest request,
        CancellationToken ct = default)
    {
        var assessment = await _safetyBudget.AssessRiskAsync(
            request.PluginId,
            request.ActionId,
            request.Parameters,
            ct);

        return Ok(assessment);
    }

    #endregion

    private static ProblemDetails CreateProblemDetails(string code, string detail)
    {
        return new ProblemDetails
        {
            Type = $"https://labomax.local/errors/{code.ToLowerInvariant()}",
            Title = code,
            Detail = detail
        };
    }
}

#region Request/Response Models

public sealed record SafetyBudgetStatus
{
    public decimal TotalBudgetUsed { get; init; }
    public decimal TotalBudgetLimit { get; init; }
    public int OperationsThisHour { get; init; }
    public int MaxOperationsPerHour { get; init; }
    public decimal CurrentRiskLevel { get; init; }
    public IReadOnlyList<ResourceBudget> Resources { get; init; } = [];
}

public sealed record ResourceBudget
{
    public string ResourceId { get; init; } = "";
    public int OperationsUsed { get; init; }
    public int MaxOperations { get; init; }
    public decimal CostUsed { get; init; }
    public decimal MaxCost { get; init; }
    public decimal RiskScore { get; init; }
    public DateTimeOffset ResetAt { get; init; }
}

public sealed record UpdateBudgetRequest
{
    public int? MaxOperationsPerHour { get; init; }
    public decimal? MaxCostPerHour { get; init; }
    public decimal? MaxRiskScore { get; init; }
}

public sealed record BudgetLimits
{
    public int? MaxOperationsPerHour { get; init; }
    public decimal? MaxCostPerHour { get; init; }
    public decimal? MaxRiskScore { get; init; }
}

public sealed record BudgetAllocationRequest
{
    public required string ResourceId { get; init; }
    public required string OperationType { get; init; }
    public decimal EstimatedCost { get; init; }
    public decimal RiskScore { get; init; }
}

public sealed record BudgetAllocation
{
    public Guid AllocationId { get; init; }
    public string ResourceId { get; init; } = "";
    public decimal AllocatedAmount { get; init; }
    public DateTimeOffset ExpiresAt { get; init; }
}

public sealed record ReleaseBudgetRequest
{
    public decimal ActualCost { get; init; }
    public bool Success { get; init; }
}

public sealed record ApprovalListResponse
{
    public required IReadOnlyList<ApprovalRequest> Items { get; init; }
    public int TotalCount { get; init; }
}

public sealed record ApprovalRequest
{
    public Guid Id { get; init; }
    public JobId JobId { get; init; }
    public StepId StepId { get; init; }
    public string PluginId { get; init; } = "";
    public string ActionId { get; init; } = "";
    public string Description { get; init; } = "";
    public RiskLevel RiskLevel { get; init; }
    public ApprovalStatus Status { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? ExpiresAt { get; init; }
    public string? DecidedBy { get; init; }
    public DateTimeOffset? DecidedAt { get; init; }
}

public sealed record ApproveRequest
{
    public string? Comment { get; init; }
}

public sealed record RejectRequest
{
    public required string Reason { get; init; }
}

public sealed record ApprovalDecisionResponse
{
    public Guid ApprovalId { get; init; }
    public string Token { get; init; } = "";
    public DateTimeOffset ExpiresAt { get; init; }
}

public sealed record RiskAssessmentRequest
{
    public required string PluginId { get; init; }
    public required string ActionId { get; init; }
    public Dictionary<string, object> Parameters { get; init; } = new();
}

public sealed record RiskAssessment
{
    public RiskLevel Level { get; init; }
    public decimal Score { get; init; }
    public IReadOnlyList<string> Factors { get; init; } = [];
    public bool RequiresApproval { get; init; }
    public string? Recommendation { get; init; }
}

public enum ApprovalStatus
{
    Pending,
    Approved,
    Rejected,
    Expired
}

#endregion

#region Interface Stubs

public interface ISafetyBudget
{
    Task<SafetyBudgetStatus> GetStatusAsync(CancellationToken ct = default);
    Task<Result<ResourceBudget>> GetResourceBudgetAsync(string resourceId, CancellationToken ct = default);
    Task<Result<ResourceBudget>> UpdateLimitsAsync(string resourceId, BudgetLimits limits, CancellationToken ct = default);
    Task<Result<BudgetAllocation>> RequestAllocationAsync(string resourceId, string operationType, decimal estimatedCost, decimal riskScore, CancellationToken ct = default);
    Task<Result<Unit>> ReleaseAllocationAsync(Guid allocationId, decimal actualCost, bool success, CancellationToken ct = default);
    Task<RiskAssessment> AssessRiskAsync(string pluginId, string actionId, Dictionary<string, object> parameters, CancellationToken ct = default);
}

public interface IApprovalService
{
    Task<IReadOnlyList<ApprovalRequest>> GetPendingApprovalsAsync(JobId? jobId, CancellationToken ct = default);
    Task<Result<ApprovalRequest>> GetApprovalAsync(Guid approvalId, CancellationToken ct = default);
    Task<Result<ApprovalDecisionResponse>> ApproveAsync(Guid approvalId, string userId, string? comment, CancellationToken ct = default);
    Task<Result<Unit>> RejectAsync(Guid approvalId, string userId, string reason, CancellationToken ct = default);
    Task<IReadOnlyList<ApprovalRequest>> GetHistoryAsync(JobId jobId, CancellationToken ct = default);
}

#endregion
