using LaboMax.Shared;
using LaboMax.Shared.Interfaces;
using LaboMax.Shared.Models;
using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;
using Telemetry = LaboMax.Shared.Telemetry;

namespace LaboMax.Core.Workflow;

/// <summary>
/// Interface for plan compilation.
/// </summary>
public interface IPlanCompiler
{
    /// <summary>
    /// Compiles a goal into a plan graph using LLM.
    /// </summary>
    Task<Result<PlanGraph>> CompileAsync(Goal goal, IExecutionContext context, CancellationToken ct = default);
}

/// <summary>
/// Interface for step execution.
/// </summary>
public interface IStepExecutor
{
    /// <summary>
    /// Executes a single step.
    /// </summary>
    Task<Result<StepResult>> ExecuteStepAsync(
        PlanStep step,
        IReadOnlyDictionary<StepId, StepResult> previousResults,
        IExecutionContext context,
        CancellationToken ct = default);
}

/// <summary>
/// DAG-based workflow engine for parallel step execution.
/// </summary>
/// <remarks>
/// Architecture: Executes plan steps as a Directed Acyclic Graph with parallelization.
/// Thread Safety: Thread-safe for concurrent step execution.
/// </remarks>
public sealed class DagWorkflowEngine : IWorkflowEngine
{
    private readonly ILogger<DagWorkflowEngine> _logger;
    private readonly IPlanCompiler _planCompiler;
    private readonly IStepExecutor _stepExecutor;
    private readonly IAuditLog _auditLog;
    private readonly ConcurrentDictionary<Guid, WorkflowRun> _activeRuns = new();

    public DagWorkflowEngine(
        ILogger<DagWorkflowEngine> logger,
        IPlanCompiler planCompiler,
        IStepExecutor stepExecutor,
        IAuditLog auditLog)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _planCompiler = planCompiler ?? throw new ArgumentNullException(nameof(planCompiler));
        _stepExecutor = stepExecutor ?? throw new ArgumentNullException(nameof(stepExecutor));
        _auditLog = auditLog ?? throw new ArgumentNullException(nameof(auditLog));
    }

    /// <inheritdoc />
    public async Task<Result<PlanGraph>> PlanAsync(
        Goal goal,
        IExecutionContext context,
        CancellationToken ct = default)
    {
        using var activity = Telemetry.StartActivity("WorkflowEngine.Plan");

        _logger.LogDebug("Planning goal: {Description}", goal.Description);

        return await _planCompiler.CompileAsync(goal, context, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<Result<WorkflowRun>> ExecuteAsync(
        PlanGraph plan,
        JobId jobId,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(plan);

        var runId = Guid.NewGuid();
        using var activity = Telemetry.StartActivity("WorkflowEngine.Execute");
        activity?.SetTag("workflow.run_id", runId.ToString());
        activity?.SetTag("workflow.step_count", plan.Steps.Count);

        var run = new WorkflowRun
        {
            RunId = runId,
            JobId = jobId,
            Plan = plan,
            Status = WorkflowRunStatus.Running,
            StartedAt = DateTimeOffset.UtcNow
        };

        _activeRuns[runId] = run;

        try
        {
            _logger.LogInformation(
                "Executing workflow {RunId} with {StepCount} steps",
                runId,
                plan.Steps.Count);

            var context = new ExecutionContext(jobId, activity?.TraceId.ToString() ?? Guid.NewGuid().ToString());
            var results = new ConcurrentDictionary<StepId, StepResult>();
            var stepsToExecute = plan.Steps.ToDictionary(s => s.Id);
            var completedSteps = new ConcurrentDictionary<StepId, bool>();

            // Build dependency lookup
            var dependencyLookup = BuildDependencyLookup(plan);
            var dependentLookup = BuildDependentLookup(plan);

            // Find initial steps (no dependencies)
            var readySteps = plan.Steps
                .Where(s => !dependencyLookup.ContainsKey(s.Id) || dependencyLookup[s.Id].Count == 0)
                .Select(s => s.Id)
                .ToHashSet();

            while (readySteps.Count > 0 || results.Count < plan.Steps.Count)
            {
                ct.ThrowIfCancellationRequested();

                if (readySteps.Count == 0 && results.Count < plan.Steps.Count)
                {
                    // Check for deadlock
                    _logger.LogError("Workflow deadlock detected - no ready steps but not all complete");
                    return CreateFailedRun(run, results, Error.Internal("Workflow deadlock detected"));
                }

                // Execute ready steps in parallel
                var parallelSteps = readySteps.Where(id => stepsToExecute[id].CanRunParallel).ToList();
                var sequentialSteps = readySteps.Except(parallelSteps).ToList();

                // Clear ready steps
                readySteps.Clear();

                // Execute parallel steps
                if (parallelSteps.Count > 0)
                {
                    var parallelTasks = parallelSteps.Select(async stepId =>
                    {
                        var step = stepsToExecute[stepId];
                        return await ExecuteStepWithLoggingAsync(step, results, context, run, ct)
                            .ConfigureAwait(false);
                    });

                    var parallelResults = await Task.WhenAll(parallelTasks).ConfigureAwait(false);

                    foreach (var (stepId, result) in parallelSteps.Zip(parallelResults))
                    {
                        if (result.IsFailure)
                        {
                            // Check if we should continue or fail
                            return await HandleStepFailureAsync(run, results, stepsToExecute[stepId], result.Error, ct)
                                .ConfigureAwait(false);
                        }

                        results[stepId] = result.Value;
                        completedSteps[stepId] = true;

                        // Find newly ready steps
                        UpdateReadySteps(stepId, dependentLookup, dependencyLookup, completedSteps, readySteps);
                    }
                }

                // Execute sequential steps one at a time
                foreach (var stepId in sequentialSteps)
                {
                    ct.ThrowIfCancellationRequested();

                    var step = stepsToExecute[stepId];
                    var result = await ExecuteStepWithLoggingAsync(step, results, context, run, ct)
                        .ConfigureAwait(false);

                    if (result.IsFailure)
                    {
                        return await HandleStepFailureAsync(run, results, step, result.Error, ct)
                            .ConfigureAwait(false);
                    }

                    results[stepId] = result.Value;
                    completedSteps[stepId] = true;

                    // Find newly ready steps
                    UpdateReadySteps(stepId, dependentLookup, dependencyLookup, completedSteps, readySteps);
                }
            }

            // All steps completed successfully
            var completedRun = run with
            {
                Status = WorkflowRunStatus.Completed,
                CompletedAt = DateTimeOffset.UtcNow,
                StepResults = results.Values.ToList(),
                FinalOutput = GetFinalOutput(plan, results)
            };

            _activeRuns[runId] = completedRun;

            _logger.LogInformation(
                "Workflow {RunId} completed successfully with {StepCount} steps",
                runId,
                results.Count);

            return completedRun;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            var cancelledRun = run with
            {
                Status = WorkflowRunStatus.Cancelled,
                CompletedAt = DateTimeOffset.UtcNow
            };
            _activeRuns[runId] = cancelledRun;
            throw;
        }
        finally
        {
            _activeRuns.TryRemove(runId, out _);
        }
    }

    /// <inheritdoc />
    public Task<Result<Unit>> CancelAsync(Guid runId, CancellationToken ct = default)
    {
        if (_activeRuns.TryGetValue(runId, out var run))
        {
            _logger.LogWarning("Workflow {RunId} cancellation requested", runId);
            // The cancellation token passed to ExecuteAsync handles the actual cancellation
            return Task.FromResult(Result.Success());
        }

        return Task.FromResult<Result<Unit>>(Error.NotFound($"Workflow run {runId} not found"));
    }

    /// <inheritdoc />
    public Task<Result<WorkflowRun>> GetRunStatusAsync(Guid runId, CancellationToken ct = default)
    {
        if (_activeRuns.TryGetValue(runId, out var run))
        {
            return Task.FromResult(Result.Success(run));
        }

        return Task.FromResult<Result<WorkflowRun>>(Error.NotFound($"Workflow run {runId} not found"));
    }

    private async Task<Result<StepResult>> ExecuteStepWithLoggingAsync(
        PlanStep step,
        ConcurrentDictionary<StepId, StepResult> previousResults,
        IExecutionContext context,
        WorkflowRun run,
        CancellationToken ct)
    {
        await _auditLog.LogAsync(new AuditEvent
        {
            Id = Guid.NewGuid(),
            EventType = AuditEventType.StepStarted,
            Severity = AuditSeverity.Info,
            Source = nameof(DagWorkflowEngine),
            Description = $"Starting step: {step.Name}",
            JobId = run.JobId,
            StepId = step.Id,
            PluginId = step.PluginId,
            ActionName = step.ActionName,
            TraceId = context.TraceId
        }, ct).ConfigureAwait(false);

        var result = await _stepExecutor.ExecuteStepAsync(
            step,
            previousResults.ToDictionary(kvp => kvp.Key, kvp => kvp.Value),
            context,
            ct).ConfigureAwait(false);

        await _auditLog.LogAsync(new AuditEvent
        {
            Id = Guid.NewGuid(),
            EventType = result.IsSuccess ? AuditEventType.StepCompleted : AuditEventType.StepFailed,
            Severity = result.IsSuccess ? AuditSeverity.Info : AuditSeverity.Error,
            Source = nameof(DagWorkflowEngine),
            Description = result.Match(
                r => $"Step completed: {step.Name} in {r.Duration.TotalMilliseconds}ms",
                e => $"Step failed: {step.Name} - {e.Message}"),
            JobId = run.JobId,
            StepId = step.Id,
            PluginId = step.PluginId,
            ActionName = step.ActionName,
            TraceId = context.TraceId,
            DurationMs = result.IsSuccess ? (long)result.Value.Duration.TotalMilliseconds : null,
            IsSuccess = result.IsSuccess,
            ErrorCode = result.IsFailure ? result.Error.Code : null,
            ErrorMessage = result.IsFailure ? result.Error.Message : null
        }, ct).ConfigureAwait(false);

        return result;
    }

    private Task<Result<WorkflowRun>> HandleStepFailureAsync(
        WorkflowRun run,
        ConcurrentDictionary<StepId, StepResult> results,
        PlanStep failedStep,
        Error error,
        CancellationToken ct)
    {
        _logger.LogError(
            "Step {StepName} failed: {Error}",
            failedStep.Name,
            error.Message);

        // Check if rollback is needed
        if (failedStep.RollbackActionName is not null)
        {
            _logger.LogInformation("Attempting rollback for step {StepName}", failedStep.Name);
            // Rollback logic would go here
        }

        return Task.FromResult(CreateFailedRun(run, results, error));
    }

    private static Result<WorkflowRun> CreateFailedRun(
        WorkflowRun run,
        ConcurrentDictionary<StepId, StepResult> results,
        Error error)
    {
        var failedRun = run with
        {
            Status = WorkflowRunStatus.Failed,
            CompletedAt = DateTimeOffset.UtcNow,
            StepResults = results.Values.ToList(),
            Error = error
        };

        return failedRun;
    }

    private static Dictionary<StepId, List<StepId>> BuildDependencyLookup(PlanGraph plan)
    {
        var lookup = new Dictionary<StepId, List<StepId>>();

        foreach (var (stepId, deps) in plan.Dependencies)
        {
            lookup[stepId] = deps.ToList();
        }

        return lookup;
    }

    private static Dictionary<StepId, List<StepId>> BuildDependentLookup(PlanGraph plan)
    {
        var lookup = new Dictionary<StepId, List<StepId>>();

        foreach (var step in plan.Steps)
        {
            lookup[step.Id] = [];
        }

        foreach (var (stepId, deps) in plan.Dependencies)
        {
            foreach (var dep in deps)
            {
                if (!lookup.ContainsKey(dep))
                {
                    lookup[dep] = [];
                }
                lookup[dep].Add(stepId);
            }
        }

        return lookup;
    }

    private static void UpdateReadySteps(
        StepId completedStep,
        Dictionary<StepId, List<StepId>> dependentLookup,
        Dictionary<StepId, List<StepId>> dependencyLookup,
        ConcurrentDictionary<StepId, bool> completedSteps,
        HashSet<StepId> readySteps)
    {
        if (!dependentLookup.TryGetValue(completedStep, out var dependents))
        {
            return;
        }

        foreach (var dependent in dependents)
        {
            if (completedSteps.ContainsKey(dependent))
            {
                continue;
            }

            // Check if all dependencies are satisfied
            if (!dependencyLookup.TryGetValue(dependent, out var deps))
            {
                readySteps.Add(dependent);
                continue;
            }

            var allDepsComplete = deps.All(d => completedSteps.ContainsKey(d));
            if (allDepsComplete)
            {
                readySteps.Add(dependent);
            }
        }
    }

    private static IReadOnlyDictionary<string, object>? GetFinalOutput(
        PlanGraph plan,
        ConcurrentDictionary<StepId, StepResult> results)
    {
        // Return output from the last step (or merge multiple terminal outputs)
        var lastStep = plan.Steps.LastOrDefault();
        if (lastStep is null)
        {
            return null;
        }

        if (results.TryGetValue(lastStep.Id, out var result))
        {
            return result.Output;
        }

        return null;
    }
}

/// <summary>
/// Execution context implementation for workflows.
/// </summary>
internal sealed class ExecutionContext : IExecutionContext
{
    private readonly Dictionary<string, object> _values = new();

    public JobId JobId { get; }
    public string TraceId { get; }

    public ExecutionContext(JobId jobId, string traceId)
    {
        JobId = jobId;
        TraceId = traceId;
    }

    public T? Get<T>(string key)
    {
        if (_values.TryGetValue(key, out var value) && value is T typedValue)
        {
            return typedValue;
        }
        return default;
    }

    public void Set<T>(string key, T value)
    {
        ArgumentNullException.ThrowIfNull(key);

        if (value is null)
        {
            _values.Remove(key);
        }
        else
        {
            _values[key] = value;
        }
    }

    public IReadOnlyDictionary<string, object> GetAll()
    {
        return _values;
    }
}
