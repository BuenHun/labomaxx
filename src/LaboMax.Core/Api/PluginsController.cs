using LaboMax.Shared;
using LaboMax.Shared.Interfaces;
using LaboMax.Shared.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace LaboMax.Core.Api;

/// <summary>
/// API controller for plugin management operations.
/// </summary>
[ApiController]
[Route("api/v1/[controller]")]
[Authorize]
[Produces("application/json")]
public sealed class PluginsController : ControllerBase
{
    private readonly IPluginRegistry _pluginRegistry;
    private readonly IPluginHost _pluginHost;
    private readonly ILogger<PluginsController> _logger;

    public PluginsController(
        IPluginRegistry pluginRegistry,
        IPluginHost pluginHost,
        ILogger<PluginsController> logger)
    {
        _pluginRegistry = pluginRegistry;
        _pluginHost = pluginHost;
        _logger = logger;
    }

    /// <summary>
    /// List all registered plugins.
    /// </summary>
    /// <param name="enabled">Filter by enabled status</param>
    /// <param name="ct">Cancellation token</param>
    /// <returns>List of plugins</returns>
    [HttpGet]
    [ProducesResponseType(typeof(PluginListResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> ListPlugins(
        [FromQuery] bool? enabled = null,
        CancellationToken ct = default)
    {
        var plugins = await _pluginRegistry.GetAllPluginsAsync(ct);

        if (enabled.HasValue)
        {
            plugins = plugins.Where(p => p.IsEnabled == enabled.Value).ToList();
        }

        var response = new PluginListResponse
        {
            Items = plugins,
            TotalCount = plugins.Count
        };

        return Ok(response);
    }

    /// <summary>
    /// Get a plugin by ID.
    /// </summary>
    /// <param name="pluginId">Plugin ID</param>
    /// <param name="ct">Cancellation token</param>
    /// <returns>Plugin details</returns>
    [HttpGet("{pluginId}")]
    [ProducesResponseType(typeof(PluginInfo), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetPlugin(string pluginId, CancellationToken ct = default)
    {
        var result = await _pluginRegistry.GetPluginAsync(pluginId, ct);

        if (result.IsFailure)
            return NotFound(CreateProblemDetails("NOT_FOUND", $"Plugin '{pluginId}' not found"));

        return Ok(result.Value);
    }

    /// <summary>
    /// Get available actions for a plugin.
    /// </summary>
    /// <param name="pluginId">Plugin ID</param>
    /// <param name="ct">Cancellation token</param>
    /// <returns>List of plugin actions</returns>
    [HttpGet("{pluginId}/actions")]
    [ProducesResponseType(typeof(IReadOnlyList<PluginActionInfo>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetPluginActions(string pluginId, CancellationToken ct = default)
    {
        var result = await _pluginRegistry.GetPluginActionsAsync(pluginId, ct);

        if (result.IsFailure)
            return NotFound(CreateProblemDetails("NOT_FOUND", $"Plugin '{pluginId}' not found"));

        return Ok(result.Value);
    }

    /// <summary>
    /// Execute a plugin action.
    /// </summary>
    /// <param name="pluginId">Plugin ID</param>
    /// <param name="actionId">Action ID</param>
    /// <param name="request">Action execution request</param>
    /// <param name="ct">Cancellation token</param>
    /// <returns>Action result</returns>
    [HttpPost("{pluginId}/actions/{actionId}/execute")]
    [ProducesResponseType(typeof(ActionExecutionResult), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> ExecuteAction(
        string pluginId,
        string actionId,
        [FromBody] ExecuteActionRequest request,
        CancellationToken ct = default)
    {
        var context = new ActionContext
        {
            JobId = request.JobId,
            StepId = request.StepId,
            Parameters = request.Parameters,
            ApprovalToken = request.ApprovalToken
        };

        var result = await _pluginHost.ExecuteActionAsync(pluginId, actionId, context, ct);

        if (result.IsFailure)
        {
            var statusCode = result.Error.Code switch
            {
                "NOT_FOUND" => StatusCodes.Status404NotFound,
                "FORBIDDEN" or "APPROVAL_REQUIRED" => StatusCodes.Status403Forbidden,
                "VALIDATION_ERROR" => StatusCodes.Status400BadRequest,
                _ => StatusCodes.Status500InternalServerError
            };

            return StatusCode(statusCode, CreateProblemDetails(result.Error.Code, result.Error.Message));
        }

        _logger.LogInformation("Executed action {PluginId}.{ActionId}", pluginId, actionId);

        return Ok(result.Value);
    }

    /// <summary>
    /// Enable a plugin.
    /// </summary>
    /// <param name="pluginId">Plugin ID</param>
    /// <param name="ct">Cancellation token</param>
    /// <returns>Updated plugin info</returns>
    [HttpPost("{pluginId}/enable")]
    [ProducesResponseType(typeof(PluginInfo), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> EnablePlugin(string pluginId, CancellationToken ct = default)
    {
        var result = await _pluginRegistry.EnablePluginAsync(pluginId, ct);

        if (result.IsFailure)
            return NotFound(CreateProblemDetails("NOT_FOUND", $"Plugin '{pluginId}' not found"));

        _logger.LogInformation("Plugin enabled: {PluginId}", pluginId);

        return Ok(result.Value);
    }

    /// <summary>
    /// Disable a plugin.
    /// </summary>
    /// <param name="pluginId">Plugin ID</param>
    /// <param name="ct">Cancellation token</param>
    /// <returns>Updated plugin info</returns>
    [HttpPost("{pluginId}/disable")]
    [ProducesResponseType(typeof(PluginInfo), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DisablePlugin(string pluginId, CancellationToken ct = default)
    {
        var result = await _pluginRegistry.DisablePluginAsync(pluginId, ct);

        if (result.IsFailure)
            return NotFound(CreateProblemDetails("NOT_FOUND", $"Plugin '{pluginId}' not found"));

        _logger.LogInformation("Plugin disabled: {PluginId}", pluginId);

        return Ok(result.Value);
    }

    /// <summary>
    /// Update plugin configuration.
    /// </summary>
    /// <param name="pluginId">Plugin ID</param>
    /// <param name="request">Configuration update request</param>
    /// <param name="ct">Cancellation token</param>
    /// <returns>Updated plugin info</returns>
    [HttpPut("{pluginId}/config")]
    [ProducesResponseType(typeof(PluginInfo), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdatePluginConfig(
        string pluginId,
        [FromBody] UpdatePluginConfigRequest request,
        CancellationToken ct = default)
    {
        var result = await _pluginRegistry.UpdateConfigAsync(pluginId, request.Config, ct);

        if (result.IsFailure)
        {
            var statusCode = result.Error.Code == "NOT_FOUND"
                ? StatusCodes.Status404NotFound
                : StatusCodes.Status400BadRequest;

            return StatusCode(statusCode, CreateProblemDetails(result.Error.Code, result.Error.Message));
        }

        _logger.LogInformation("Plugin config updated: {PluginId}", pluginId);

        return Ok(result.Value);
    }

    /// <summary>
    /// Get plugin health status.
    /// </summary>
    /// <param name="pluginId">Plugin ID</param>
    /// <param name="ct">Cancellation token</param>
    /// <returns>Plugin health status</returns>
    [HttpGet("{pluginId}/health")]
    [ProducesResponseType(typeof(PluginHealthStatus), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetPluginHealth(string pluginId, CancellationToken ct = default)
    {
        var result = await _pluginHost.GetHealthAsync(pluginId, ct);

        if (result.IsFailure)
            return NotFound(CreateProblemDetails("NOT_FOUND", $"Plugin '{pluginId}' not found"));

        return Ok(result.Value);
    }

    /// <summary>
    /// Restart a plugin.
    /// </summary>
    /// <param name="pluginId">Plugin ID</param>
    /// <param name="ct">Cancellation token</param>
    /// <returns>Updated plugin info</returns>
    [HttpPost("{pluginId}/restart")]
    [ProducesResponseType(typeof(PluginInfo), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RestartPlugin(string pluginId, CancellationToken ct = default)
    {
        var result = await _pluginHost.RestartPluginAsync(pluginId, ct);

        if (result.IsFailure)
            return NotFound(CreateProblemDetails("NOT_FOUND", $"Plugin '{pluginId}' not found"));

        _logger.LogInformation("Plugin restarted: {PluginId}", pluginId);

        return Ok(result.Value);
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

public sealed record PluginListResponse
{
    public required IReadOnlyList<PluginInfo> Items { get; init; }
    public int TotalCount { get; init; }
}

public sealed record ExecuteActionRequest
{
    public JobId? JobId { get; init; }
    public StepId? StepId { get; init; }
    public Dictionary<string, object> Parameters { get; init; } = new();
    public string? ApprovalToken { get; init; }
}

public sealed record UpdatePluginConfigRequest
{
    public Dictionary<string, object> Config { get; init; } = new();
}

public sealed record ActionExecutionResult
{
    public bool Success { get; init; }
    public object? Data { get; init; }
    public string? Error { get; init; }
    public TimeSpan Duration { get; init; }
}

public sealed record PluginHealthStatus
{
    public string PluginId { get; init; } = "";
    public bool IsHealthy { get; init; }
    public DateTimeOffset LastCheck { get; init; }
    public string? LastError { get; init; }
    public int RestartCount { get; init; }
    public TimeSpan Uptime { get; init; }
}

#endregion

#region Interface Stubs

public interface IPluginRegistry
{
    Task<IReadOnlyList<PluginInfo>> GetAllPluginsAsync(CancellationToken ct = default);
    Task<Result<PluginInfo>> GetPluginAsync(string pluginId, CancellationToken ct = default);
    Task<Result<IReadOnlyList<PluginActionInfo>>> GetPluginActionsAsync(string pluginId, CancellationToken ct = default);
    Task<Result<PluginInfo>> EnablePluginAsync(string pluginId, CancellationToken ct = default);
    Task<Result<PluginInfo>> DisablePluginAsync(string pluginId, CancellationToken ct = default);
    Task<Result<PluginInfo>> UpdateConfigAsync(string pluginId, Dictionary<string, object> config, CancellationToken ct = default);
}

public interface IPluginHost
{
    Task<Result<ActionExecutionResult>> ExecuteActionAsync(string pluginId, string actionId, ActionContext context, CancellationToken ct = default);
    Task<Result<PluginHealthStatus>> GetHealthAsync(string pluginId, CancellationToken ct = default);
    Task<Result<PluginInfo>> RestartPluginAsync(string pluginId, CancellationToken ct = default);
}

public sealed record PluginInfo
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Version { get; init; } = "";
    public string Description { get; init; } = "";
    public bool IsEnabled { get; init; }
    public PluginStatus Status { get; init; }
    public IReadOnlyList<string> Capabilities { get; init; } = [];
}

public sealed record PluginActionInfo
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    public RiskLevel RiskLevel { get; init; }
    public JsonSchema? InputSchema { get; init; }
    public JsonSchema? OutputSchema { get; init; }
}

public sealed record ActionContext
{
    public JobId? JobId { get; init; }
    public StepId? StepId { get; init; }
    public Dictionary<string, object> Parameters { get; init; } = new();
    public string? ApprovalToken { get; init; }
}

public sealed record JsonSchema
{
    public string Type { get; init; } = "object";
    public Dictionary<string, object>? Properties { get; init; }
    public IReadOnlyList<string>? Required { get; init; }
}

public enum PluginStatus
{
    Unknown,
    Loading,
    Running,
    Stopped,
    Error
}

public enum RiskLevel
{
    None,
    Low,
    Medium,
    High,
    Critical
}

#endregion
