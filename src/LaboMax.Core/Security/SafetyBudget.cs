using LaboMax.Shared;
using LaboMax.Shared.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Collections.Concurrent;
using Telemetry = LaboMax.Shared.Telemetry;

namespace LaboMax.Core.Security;

/// <summary>
/// Safety budget manager for controlling destructive operations.
/// </summary>
/// <remarks>
/// Architecture: Implements a budget system for high-risk operations.
/// Each risk level has a daily budget that depletes with operations.
/// Thread Safety: Thread-safe via concurrent collections.
/// </remarks>
public sealed class SafetyBudgetManager : ISafetyBudgetManager
{
    private readonly ILogger<SafetyBudgetManager> _logger;
    private readonly SecurityOptions _options;
    private readonly ConcurrentDictionary<RiskLevel, BudgetState> _budgets = new();
    private readonly ConcurrentDictionary<string, List<BudgetUsage>> _usageHistory = new();
    private readonly object _resetLock = new();
    private DateOnly _lastResetDate;

    public SafetyBudgetManager(
        ILogger<SafetyBudgetManager> logger,
        IOptions<SecurityOptions> options)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
        _lastResetDate = DateOnly.FromDateTime(DateTime.UtcNow);

        InitializeBudgets();
    }

    private void InitializeBudgets()
    {
        _budgets[RiskLevel.Low] = new BudgetState
        {
            DailyLimit = _options.DailyBudget.LowRisk,
            Remaining = _options.DailyBudget.LowRisk,
            Used = 0
        };

        _budgets[RiskLevel.Medium] = new BudgetState
        {
            DailyLimit = _options.DailyBudget.MediumRisk,
            Remaining = _options.DailyBudget.MediumRisk,
            Used = 0
        };

        _budgets[RiskLevel.High] = new BudgetState
        {
            DailyLimit = _options.DailyBudget.HighRisk,
            Remaining = _options.DailyBudget.HighRisk,
            Used = 0
        };

        _budgets[RiskLevel.Critical] = new BudgetState
        {
            DailyLimit = _options.DailyBudget.CriticalRisk,
            Remaining = _options.DailyBudget.CriticalRisk,
            Used = 0
        };
    }

    /// <inheritdoc />
    public Task<Result<Unit>> RequestBudgetAsync(
        RiskLevel riskLevel,
        int amount,
        string reason,
        CancellationToken ct = default)
    {
        EnsureDailyReset();

        if (!_budgets.TryGetValue(riskLevel, out var state))
        {
            return Task.FromResult<Result<Unit>>(
                Error.Internal($"Unknown risk level: {riskLevel}"));
        }

        lock (state)
        {
            if (state.Remaining < amount)
            {
                _logger.LogWarning(
                    "Safety budget exceeded: {RiskLevel} requested {Amount}, remaining {Remaining}",
                    riskLevel,
                    amount,
                    state.Remaining);

                Telemetry.SafetyBudgetExceeded.Add(1,
                    new KeyValuePair<string, object?>("risk_level", riskLevel.ToString()));

                return Task.FromResult<Result<Unit>>(
                    Error.SafetyBudgetExceeded(
                        $"Safety budget exceeded for {riskLevel} operations. " +
                        $"Requested: {amount}, Remaining: {state.Remaining}"));
            }

            state.Remaining -= amount;
            state.Used += amount;
        }

        // Record usage
        var usage = new BudgetUsage
        {
            RiskLevel = riskLevel,
            Amount = amount,
            Reason = reason,
            Timestamp = DateTimeOffset.UtcNow
        };

        var today = DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd");
        _usageHistory.AddOrUpdate(
            today,
            _ => [usage],
            (_, list) => { list.Add(usage); return list; });

        _logger.LogInformation(
            "Budget consumed: {RiskLevel} amount={Amount} reason={Reason}",
            riskLevel,
            amount,
            reason);

        return Task.FromResult(Result.Success());
    }

    /// <inheritdoc />
    public Task<Result<SafetyBudgetStatus>> GetBudgetStatusAsync(CancellationToken ct = default)
    {
        EnsureDailyReset();

        var status = new SafetyBudgetStatus
        {
            AsOf = DateTimeOffset.UtcNow,
            Budgets = _budgets.ToDictionary(
                kvp => kvp.Key,
                kvp => new BudgetInfo
                {
                    DailyLimit = kvp.Value.DailyLimit,
                    Remaining = kvp.Value.Remaining,
                    Used = kvp.Value.Used,
                    PercentUsed = kvp.Value.DailyLimit > 0
                        ? (double)kvp.Value.Used / kvp.Value.DailyLimit * 100
                        : 0
                })
        };

        return Task.FromResult(Result.Success(status));
    }

    /// <inheritdoc />
    public Task<Result<Unit>> RefundBudgetAsync(
        RiskLevel riskLevel,
        int amount,
        string reason,
        CancellationToken ct = default)
    {
        if (!_budgets.TryGetValue(riskLevel, out var state))
        {
            return Task.FromResult<Result<Unit>>(
                Error.Internal($"Unknown risk level: {riskLevel}"));
        }

        lock (state)
        {
            state.Remaining = Math.Min(state.Remaining + amount, state.DailyLimit);
            state.Used = Math.Max(state.Used - amount, 0);
        }

        _logger.LogInformation(
            "Budget refunded: {RiskLevel} amount={Amount} reason={Reason}",
            riskLevel,
            amount,
            reason);

        return Task.FromResult(Result.Success());
    }

    /// <inheritdoc />
    public Task<Result<IReadOnlyList<BudgetUsage>>> GetUsageHistoryAsync(
        DateOnly? date = null,
        CancellationToken ct = default)
    {
        var targetDate = (date ?? DateOnly.FromDateTime(DateTime.UtcNow)).ToString("yyyy-MM-dd");

        if (_usageHistory.TryGetValue(targetDate, out var usage))
        {
            return Task.FromResult(Result.Success<IReadOnlyList<BudgetUsage>>(usage.ToList()));
        }

        return Task.FromResult(Result.Success<IReadOnlyList<BudgetUsage>>([]));
    }

    private void EnsureDailyReset()
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        if (today > _lastResetDate)
        {
            lock (_resetLock)
            {
                if (today > _lastResetDate)
                {
                    _logger.LogInformation("Resetting daily safety budgets");
                    InitializeBudgets();
                    _lastResetDate = today;
                }
            }
        }
    }

    private class BudgetState
    {
        public int DailyLimit { get; init; }
        public int Remaining { get; set; }
        public int Used { get; set; }
    }
}

/// <summary>
/// Safety budget manager interface.
/// </summary>
public interface ISafetyBudgetManager
{
    Task<Result<Unit>> RequestBudgetAsync(
        RiskLevel riskLevel,
        int amount,
        string reason,
        CancellationToken ct = default);

    Task<Result<SafetyBudgetStatus>> GetBudgetStatusAsync(CancellationToken ct = default);

    Task<Result<Unit>> RefundBudgetAsync(
        RiskLevel riskLevel,
        int amount,
        string reason,
        CancellationToken ct = default);

    Task<Result<IReadOnlyList<BudgetUsage>>> GetUsageHistoryAsync(
        DateOnly? date = null,
        CancellationToken ct = default);
}

/// <summary>
/// Current budget status.
/// </summary>
public sealed class SafetyBudgetStatus
{
    public required DateTimeOffset AsOf { get; init; }
    public required Dictionary<RiskLevel, BudgetInfo> Budgets { get; init; }
}

/// <summary>
/// Budget information for a risk level.
/// </summary>
public sealed class BudgetInfo
{
    public required int DailyLimit { get; init; }
    public required int Remaining { get; init; }
    public required int Used { get; init; }
    public required double PercentUsed { get; init; }
}

/// <summary>
/// Budget usage record.
/// </summary>
public sealed class BudgetUsage
{
    public required RiskLevel RiskLevel { get; init; }
    public required int Amount { get; init; }
    public required string Reason { get; init; }
    public required DateTimeOffset Timestamp { get; init; }
}
