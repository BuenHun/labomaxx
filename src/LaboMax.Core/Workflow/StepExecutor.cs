using LaboMax.Core.Policy;
using LaboMax.SDK;
using LaboMax.Shared;
using LaboMax.Shared.Interfaces;
using LaboMax.Shared.Models;
using Microsoft.Extensions.Logging;
using Polly;
using System.Diagnostics;
using Telemetry = LaboMax.Shared.Telemetry;

namespace LaboMax.Core.Workflow;

/// <summary>
/// Executes individual workflow steps with retry and rollback support.
/// </summary>
/// <remarks>
/// Architecture: Step execution with resilience patterns.
/// Thread Safety: Thread-safe for concurrent step execution.
/// </remarks>
public sealed class StepExecutor : IStepExecutor
{
    private readonly ILogger<StepExecutor> _logger;
    private readonly IPluginManager _pluginManager;
    private readonly IPolicyEngine _policyEngine;

    public StepExecutor(
        ILogger<StepExecutor> logger,
        IPluginManager pluginManager,
        IPolicyEngine policyEngine)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _pluginManager = pluginManager ?? throw new ArgumentNullException(nameof(pluginManager));
        _policyEngine = policyEngine ?? throw new ArgumentNullException(nameof(policyEngine));
    }

    /// <inheritdoc />
    public async Task<Result<StepResult>> ExecuteStepAsync(
        PlanStep step,
        IReadOnlyDictionary<StepId, StepResult> previousResults,
        IExecutionContext context,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(step);

        using var activity = Telemetry.StartStepActivity(
            step.Id.ToString(),
            step.Name,
            step.PluginId);

        var stopwatch = Stopwatch.StartNew();
        var attemptNumber = 0;

        _logger.LogDebug(
            "Executing step {StepName} ({PluginId}.{ActionName})",
            step.Name,
            step.PluginId,
            step.ActionName);

        // Resolve input variables from previous step outputs
        var resolvedInput = ResolveInputVariables(step.Input, previousResults);

        // Create action input
        var actionInput = new ActionInput
        {
            ActionName = step.ActionName,
            Parameters = resolvedInput,
            IdempotencyKey = Guid.NewGuid(),
            JobId = context.JobId,
            StepId = step.Id,
            TraceId = context.TraceId,
            Timeout = step.Timeout
        };

        // Check policy
        var policyResult = await _policyEngine.EvaluateAsync(actionInput, context, ct)
            .ConfigureAwait(false);

        if (policyResult.IsFailure)
        {
            return CreateFailedResult(step, stopwatch, policyResult.Error, attemptNumber);
        }

        if (!policyResult.Value.IsAllowed)
        {
            var error = Error.Forbidden(
                policyResult.Value.Reason ?? "Action not allowed by policy");
            return CreateFailedResult(step, stopwatch, error, attemptNumber);
        }

        // Get the plugin
        var pluginResult = await _pluginManager.GetPluginAsync(step.PluginId, ct)
            .ConfigureAwait(false);

        if (pluginResult.IsFailure)
        {
            return CreateFailedResult(step, stopwatch, pluginResult.Error, attemptNumber);
        }

        var plugin = pluginResult.Value;

        if (plugin is not IActionPlugin actionPlugin)
        {
            var error = Error.PluginError(step.PluginId, "Plugin does not support actions");
            return CreateFailedResult(step, stopwatch, error, attemptNumber);
        }

        // Build retry policy
        var retryPolicy = BuildRetryPolicy(step.RetryPolicy);

        // Execute with retry
        try
        {
            var result = await retryPolicy.ExecuteAsync(async (ctx, token) =>
            {
                attemptNumber++;
                _logger.LogDebug(
                    "Step {StepName} attempt {Attempt}",
                    step.Name,
                    attemptNumber);

                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeoutCts.CancelAfter(step.Timeout);

                return await actionPlugin.ExecuteAsync(actionInput, timeoutCts.Token)
                    .ConfigureAwait(false);
            }, new Context(), ct).ConfigureAwait(false);

            stopwatch.Stop();

            if (result.IsSuccess)
            {
                Telemetry.PluginActions.Add(1,
                    new KeyValuePair<string, object?>("plugin.id", step.PluginId),
                    new KeyValuePair<string, object?>("action.name", step.ActionName),
                    new KeyValuePair<string, object?>("status", "success"));

                Telemetry.PluginActionDuration.Record(
                    stopwatch.ElapsedMilliseconds,
                    new KeyValuePair<string, object?>("plugin.id", step.PluginId),
                    new KeyValuePair<string, object?>("action.name", step.ActionName));

                return new StepResult
                {
                    StepId = step.Id,
                    Status = StepStatus.Completed,
                    Output = result.Value.Data,
                    StartedAt = DateTimeOffset.UtcNow - stopwatch.Elapsed,
                    CompletedAt = DateTimeOffset.UtcNow,
                    AttemptNumber = attemptNumber
                };
            }

            return CreateFailedResult(step, stopwatch, result.Error, attemptNumber);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            _logger.LogError(ex, "Step {StepName} failed with exception", step.Name);
            Telemetry.RecordException(activity, ex);

            var error = Error.PluginError(step.PluginId, ex.Message, step.ActionName);
            return CreateFailedResult(step, stopwatch, error, attemptNumber);
        }
    }

    private Result<StepResult> CreateFailedResult(
        PlanStep step,
        Stopwatch stopwatch,
        Error error,
        int attemptNumber)
    {
        stopwatch.Stop();

        Telemetry.PluginErrors.Add(1,
            new KeyValuePair<string, object?>("plugin.id", step.PluginId),
            new KeyValuePair<string, object?>("action.name", step.ActionName),
            new KeyValuePair<string, object?>("error.code", error.Code));

        return new StepResult
        {
            StepId = step.Id,
            Status = StepStatus.Failed,
            Error = error,
            StartedAt = DateTimeOffset.UtcNow - stopwatch.Elapsed,
            CompletedAt = DateTimeOffset.UtcNow,
            AttemptNumber = attemptNumber
        };
    }

    private IReadOnlyDictionary<string, object> ResolveInputVariables(
        IReadOnlyDictionary<string, object> input,
        IReadOnlyDictionary<StepId, StepResult> previousResults)
    {
        var resolved = new Dictionary<string, object>();

        foreach (var (key, value) in input)
        {
            resolved[key] = ResolveValue(value, previousResults);
        }

        return resolved;
    }

    private object ResolveValue(
        object value,
        IReadOnlyDictionary<StepId, StepResult> previousResults)
    {
        if (value is string strValue && strValue.StartsWith("${") && strValue.EndsWith("}"))
        {
            // Parse variable reference: ${step_id.output_key}
            var varPath = strValue[2..^1];
            var parts = varPath.Split('.', 2);

            if (parts.Length == 2)
            {
                var stepIdStr = parts[0];
                var outputKey = parts[1];

                // Find the step result
                foreach (var (stepId, result) in previousResults)
                {
                    if (stepId.ToString() == stepIdStr ||
                        stepId.Value.ToString().StartsWith(stepIdStr, StringComparison.OrdinalIgnoreCase))
                    {
                        if (result.Output?.TryGetValue(outputKey, out var outputValue) == true)
                        {
                            return outputValue;
                        }
                    }
                }
            }
        }

        if (value is IDictionary<string, object> dict)
        {
            return dict.ToDictionary(
                kvp => kvp.Key,
                kvp => ResolveValue(kvp.Value, previousResults));
        }

        if (value is IEnumerable<object> array)
        {
            return array.Select(v => ResolveValue(v, previousResults)).ToArray();
        }

        return value;
    }

    private static IAsyncPolicy<Result<ActionOutput>> BuildRetryPolicy(RetryPolicy? config)
    {
        config ??= new RetryPolicy();

        var delays = Enumerable.Range(1, config.MaxAttempts - 1)
            .Select(attempt =>
            {
                var delay = config.InitialDelay * Math.Pow(config.BackoffMultiplier, attempt - 1);
                if (delay > config.MaxDelay)
                {
                    delay = config.MaxDelay;
                }

                if (config.AddJitter)
                {
                    // Add up to 20% jitter
                    var jitter = Random.Shared.NextDouble() * 0.2 * delay.TotalMilliseconds;
                    delay = delay.Add(TimeSpan.FromMilliseconds(jitter));
                }

                return delay;
            });

        return Policy<Result<ActionOutput>>
            .Handle<Exception>(ex => ex is not OperationCanceledException)
            .OrResult(r => r.IsFailure && IsRetryableError(r.Error, config))
            .WaitAndRetryAsync(delays);
    }

    private static bool IsRetryableError(Error error, RetryPolicy config)
    {
        if (config.RetryOnErrorCodes?.Count > 0)
        {
            return config.RetryOnErrorCodes.Contains(error.Code);
        }

        // Default: retry transient errors
        return error.Category is
            ErrorCategory.Timeout or
            ErrorCategory.RateLimit or
            ErrorCategory.External or
            ErrorCategory.CircuitBreaker;
    }
}

/// <summary>
/// Interface for managing plugins.
/// </summary>
public interface IPluginManager
{
    /// <summary>
    /// Gets a plugin by ID.
    /// </summary>
    Task<Result<ILaboMaxPlugin>> GetPluginAsync(string pluginId, CancellationToken ct = default);

    /// <summary>
    /// Lists all loaded plugins.
    /// </summary>
    Task<IReadOnlyList<PluginStatus>> ListPluginsAsync(CancellationToken ct = default);
}
