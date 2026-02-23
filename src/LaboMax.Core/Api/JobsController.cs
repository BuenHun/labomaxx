using LaboMax.Shared;
using LaboMax.Shared.Interfaces;
using LaboMax.Shared.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace LaboMax.Core.Api;

/// <summary>
/// API controller for job management operations.
/// </summary>
[ApiController]
[Route("api/v1/[controller]")]
// [Authorize] // Disabled for development
[Produces("application/json")]
public sealed class JobsController : ControllerBase
{
    private readonly IJobService _jobService;
    private readonly ILogger<JobsController> _logger;

    public JobsController(IJobService jobService, ILogger<JobsController> logger)
    {
        _jobService = jobService;
        _logger = logger;
    }

    /// <summary>
    /// List all jobs with optional filtering.
    /// </summary>
    /// <param name="status">Filter by status</param>
    /// <param name="limit">Maximum number of results (default: 20, max: 100)</param>
    /// <param name="cursor">Pagination cursor</param>
    /// <param name="ct">Cancellation token</param>
    /// <returns>List of jobs</returns>
    [HttpGet]
    [ProducesResponseType(typeof(JobListResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ListJobs(
        [FromQuery] JobStatus? status = null,
        [FromQuery] int limit = 20,
        [FromQuery] string? cursor = null,
        CancellationToken ct = default)
    {
        limit = Math.Clamp(limit, 1, 100);

        var query = new JobQuery
        {
            Status = status,
            Limit = limit,
            Cursor = cursor
        };

        var result = await _jobService.ListJobsAsync(query, ct);

        if (result.IsFailure)
            return ToActionResult(result.Error);

        return Ok(result.Value);
    }

    /// <summary>
    /// Get a job by ID.
    /// </summary>
    /// <param name="jobId">Job ID</param>
    /// <param name="ct">Cancellation token</param>
    /// <returns>Job details</returns>
    [HttpGet("{jobId}")]
    [ProducesResponseType(typeof(Job), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetJob(Guid jobId, CancellationToken ct = default)
    {
        var result = await _jobService.GetJobAsync(new JobId(jobId), ct);

        if (result.IsFailure)
            return ToActionResult(result.Error);

        return Ok(result.Value);
    }

    /// <summary>
    /// Create a new job.
    /// </summary>
    /// <param name="request">Job creation request</param>
    /// <param name="ct">Cancellation token</param>
    /// <returns>Created job</returns>
    [HttpPost]
    [ProducesResponseType(typeof(Job), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(Job), StatusCodes.Status202Accepted)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> CreateJob(
        [FromBody] CreateJobRequest request,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Goal?.Description))
            return BadRequest(CreateProblemDetails("VALIDATION_ERROR", "Goal description is required"));

        var goal = new Goal
        {
            Description = request.Goal.Description,
            Context = request.Goal.Context is not null
                ? System.Text.Json.JsonSerializer.Serialize(request.Goal.Context)
                : null
        };

        var result = await _jobService.CreateJobAsync(goal, request.Options, ct);

        if (result.IsFailure)
            return ToActionResult(result.Error);

        var job = result.Value;

        _logger.LogInformation("Job created: {JobId}", job.Id);

        // Return 201 if completed synchronously, 202 if async
        if (job.Status == JobStatus.Completed)
            return CreatedAtAction(nameof(GetJob), new { jobId = job.Id.Value }, job);

        return AcceptedAtAction(nameof(GetJob), new { jobId = job.Id.Value }, job);
    }

    /// <summary>
    /// Cancel a job.
    /// </summary>
    /// <param name="jobId">Job ID</param>
    /// <param name="ct">Cancellation token</param>
    /// <returns>No content on success</returns>
    [HttpDelete("{jobId}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CancelJob(Guid jobId, CancellationToken ct = default)
    {
        var result = await _jobService.CancelJobAsync(new JobId(jobId), ct);

        if (result.IsFailure)
            return ToActionResult(result.Error);

        _logger.LogInformation("Job cancelled: {JobId}", jobId);

        return NoContent();
    }

    /// <summary>
    /// Get job execution steps.
    /// </summary>
    /// <param name="jobId">Job ID</param>
    /// <param name="ct">Cancellation token</param>
    /// <returns>List of step results</returns>
    [HttpGet("{jobId}/steps")]
    [ProducesResponseType(typeof(IReadOnlyList<StepResult>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetJobSteps(Guid jobId, CancellationToken ct = default)
    {
        var result = await _jobService.GetJobStepsAsync(new JobId(jobId), ct);

        if (result.IsFailure)
            return ToActionResult(result.Error);

        return Ok(result.Value);
    }

    /// <summary>
    /// Retry a failed job.
    /// </summary>
    /// <param name="jobId">Job ID</param>
    /// <param name="ct">Cancellation token</param>
    /// <returns>Updated job</returns>
    [HttpPost("{jobId}/retry")]
    [ProducesResponseType(typeof(Job), StatusCodes.Status202Accepted)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RetryJob(Guid jobId, CancellationToken ct = default)
    {
        var result = await _jobService.RetryJobAsync(new JobId(jobId), ct);

        if (result.IsFailure)
            return ToActionResult(result.Error);

        _logger.LogInformation("Job retrying: {JobId}", jobId);

        return AcceptedAtAction(nameof(GetJob), new { jobId }, result.Value);
    }

    /// <summary>
    /// Pause a running job.
    /// </summary>
    /// <param name="jobId">Job ID</param>
    /// <param name="ct">Cancellation token</param>
    /// <returns>Updated job</returns>
    [HttpPost("{jobId}/pause")]
    [ProducesResponseType(typeof(Job), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> PauseJob(Guid jobId, CancellationToken ct = default)
    {
        var result = await _jobService.PauseJobAsync(new JobId(jobId), ct);

        if (result.IsFailure)
            return ToActionResult(result.Error);

        return Ok(result.Value);
    }

    /// <summary>
    /// Resume a paused job.
    /// </summary>
    /// <param name="jobId">Job ID</param>
    /// <param name="ct">Cancellation token</param>
    /// <returns>Updated job</returns>
    [HttpPost("{jobId}/resume")]
    [ProducesResponseType(typeof(Job), StatusCodes.Status202Accepted)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> ResumeJob(Guid jobId, CancellationToken ct = default)
    {
        var result = await _jobService.ResumeJobAsync(new JobId(jobId), ct);

        if (result.IsFailure)
            return ToActionResult(result.Error);

        return AcceptedAtAction(nameof(GetJob), new { jobId }, result.Value);
    }

    private IActionResult ToActionResult(Error error)
    {
        var statusCode = error.Code switch
        {
            var c when c.StartsWith("NOT_FOUND") => StatusCodes.Status404NotFound,
            var c when c.StartsWith("VALIDATION") => StatusCodes.Status400BadRequest,
            var c when c.StartsWith("FORBIDDEN") => StatusCodes.Status403Forbidden,
            var c when c.StartsWith("CONFLICT") => StatusCodes.Status409Conflict,
            var c when c.StartsWith("RATE_LIMIT") => StatusCodes.Status429TooManyRequests,
            _ => StatusCodes.Status500InternalServerError
        };

        var problemDetails = CreateProblemDetails(error.Code, error.Message);

        return StatusCode(statusCode, problemDetails);
    }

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

public sealed record CreateJobRequest
{
    public required GoalRequest Goal { get; init; }
    public JobOptions? Options { get; init; }
}

public sealed record GoalRequest
{
    public required string Description { get; init; }
    public Dictionary<string, object>? Context { get; init; }
}

public sealed record JobOptions
{
    public int MaxSteps { get; init; } = 20;
    public int Timeout { get; init; } = 300;
    public string Priority { get; init; } = "normal";
}

public sealed record JobListResponse
{
    public required IReadOnlyList<Job> Items { get; init; }
    public string? NextCursor { get; init; }
    public int TotalCount { get; init; }
}

public sealed record JobQuery
{
    public JobStatus? Status { get; init; }
    public int Limit { get; init; } = 20;
    public string? Cursor { get; init; }
}

#endregion

#region Service Interface

public interface IJobService
{
    Task<Result<JobListResponse>> ListJobsAsync(JobQuery query, CancellationToken ct = default);
    Task<Result<Job>> GetJobAsync(JobId id, CancellationToken ct = default);
    Task<Result<Job>> CreateJobAsync(Goal goal, JobOptions? options, CancellationToken ct = default);
    Task<Result<Unit>> CancelJobAsync(JobId id, CancellationToken ct = default);
    Task<Result<IReadOnlyList<StepResult>>> GetJobStepsAsync(JobId id, CancellationToken ct = default);
    Task<Result<Job>> RetryJobAsync(JobId id, CancellationToken ct = default);
    Task<Result<Job>> PauseJobAsync(JobId id, CancellationToken ct = default);
    Task<Result<Job>> ResumeJobAsync(JobId id, CancellationToken ct = default);
}

#endregion
