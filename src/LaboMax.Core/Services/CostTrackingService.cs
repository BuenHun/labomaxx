using LaboMax.Shared;
using LaboMax.Shared.Models;
using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;

namespace LaboMax.Core.Services;

/// <summary>
/// LLM API 비용 추적 서비스.
/// 토큰 사용량, 비용 계산, 예산 관리 제공.
/// </summary>
public sealed class CostTrackingService : ICostTrackingService
{
    private readonly ILogger<CostTrackingService> _logger;
    private readonly ConcurrentDictionary<string, ProviderPricing> _pricing = new();
    private readonly ConcurrentDictionary<string, UsageRecord> _dailyUsage = new();
    private readonly ConcurrentBag<UsageEvent> _usageHistory = new();
    private readonly object _lock = new();

    // 예산 설정
    private decimal _dailyBudget = 100.00m;
    private decimal _monthlyBudget = 1000.00m;
    private bool _alertOnThreshold = true;
    private decimal _alertThreshold = 0.8m; // 80%

    public CostTrackingService(ILogger<CostTrackingService> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        InitializeDefaultPricing();
    }

    private void InitializeDefaultPricing()
    {
        // OpenAI 가격 (2024년 기준, USD per 1K tokens)
        _pricing["openai:gpt-4-turbo"] = new ProviderPricing("openai", "gpt-4-turbo", 0.01m, 0.03m);
        _pricing["openai:gpt-4"] = new ProviderPricing("openai", "gpt-4", 0.03m, 0.06m);
        _pricing["openai:gpt-3.5-turbo"] = new ProviderPricing("openai", "gpt-3.5-turbo", 0.0005m, 0.0015m);
        _pricing["openai:gpt-4o"] = new ProviderPricing("openai", "gpt-4o", 0.005m, 0.015m);
        _pricing["openai:gpt-4o-mini"] = new ProviderPricing("openai", "gpt-4o-mini", 0.00015m, 0.0006m);

        // Anthropic 가격
        _pricing["anthropic:claude-3-opus"] = new ProviderPricing("anthropic", "claude-3-opus", 0.015m, 0.075m);
        _pricing["anthropic:claude-3-sonnet"] = new ProviderPricing("anthropic", "claude-3-sonnet", 0.003m, 0.015m);
        _pricing["anthropic:claude-3-haiku"] = new ProviderPricing("anthropic", "claude-3-haiku", 0.00025m, 0.00125m);
        _pricing["anthropic:claude-3.5-sonnet"] = new ProviderPricing("anthropic", "claude-3.5-sonnet", 0.003m, 0.015m);

        // Ollama (로컬 - 무료)
        _pricing["ollama:*"] = new ProviderPricing("ollama", "*", 0m, 0m);

        _logger.LogInformation("Initialized pricing for {Count} models", _pricing.Count);
    }

    #region Usage Tracking

    /// <summary>
    /// 사용량 기록
    /// </summary>
    public Result<Unit> RecordUsage(
        string provider,
        string model,
        int inputTokens,
        int outputTokens,
        string? jobId = null,
        Dictionary<string, string>? metadata = null)
    {
        var pricingKey = $"{provider}:{model}";
        var pricing = _pricing.GetValueOrDefault(pricingKey)
                   ?? _pricing.GetValueOrDefault($"{provider}:*")
                   ?? new ProviderPricing(provider, model, 0, 0);

        var cost = CalculateCost(pricing, inputTokens, outputTokens);

        var usageEvent = new UsageEvent(
            Id: Guid.NewGuid(),
            Timestamp: DateTimeOffset.UtcNow,
            Provider: provider,
            Model: model,
            InputTokens: inputTokens,
            OutputTokens: outputTokens,
            TotalTokens: inputTokens + outputTokens,
            Cost: cost,
            JobId: jobId,
            Metadata: metadata ?? new()
        );

        _usageHistory.Add(usageEvent);
        UpdateDailyUsage(usageEvent);

        _logger.LogDebug(
            "Recorded usage: {Provider}/{Model} - {Tokens} tokens, ${Cost:F4}",
            provider, model, inputTokens + outputTokens, cost);

        // 예산 경고 확인
        CheckBudgetAlerts();

        return Result<Unit>.Success(Unit.Value);
    }

    private void UpdateDailyUsage(UsageEvent evt)
    {
        var dateKey = evt.Timestamp.ToString("yyyy-MM-dd");

        lock (_lock)
        {
            if (!_dailyUsage.TryGetValue(dateKey, out var record))
            {
                record = new UsageRecord(dateKey, 0, 0, 0, 0m);
            }

            _dailyUsage[dateKey] = record with
            {
                InputTokens = record.InputTokens + evt.InputTokens,
                OutputTokens = record.OutputTokens + evt.OutputTokens,
                RequestCount = record.RequestCount + 1,
                TotalCost = record.TotalCost + evt.Cost
            };
        }
    }

    private decimal CalculateCost(ProviderPricing pricing, int inputTokens, int outputTokens)
    {
        var inputCost = (inputTokens / 1000m) * pricing.InputPricePerK;
        var outputCost = (outputTokens / 1000m) * pricing.OutputPricePerK;
        return inputCost + outputCost;
    }

    #endregion

    #region Cost Queries

    /// <summary>
    /// 오늘 사용량 조회
    /// </summary>
    public Result<UsageRecord> GetTodayUsage()
    {
        var dateKey = DateTimeOffset.UtcNow.ToString("yyyy-MM-dd");
        var record = _dailyUsage.GetValueOrDefault(dateKey)
                  ?? new UsageRecord(dateKey, 0, 0, 0, 0m);

        return Result<UsageRecord>.Success(record);
    }

    /// <summary>
    /// 기간별 사용량 조회
    /// </summary>
    public Result<List<UsageRecord>> GetUsageByDateRange(DateTimeOffset from, DateTimeOffset to)
    {
        var records = _dailyUsage.Values
            .Where(r =>
            {
                var date = DateTimeOffset.Parse(r.Date);
                return date >= from && date <= to;
            })
            .OrderBy(r => r.Date)
            .ToList();

        return Result<List<UsageRecord>>.Success(records);
    }

    /// <summary>
    /// 이번 달 총 비용
    /// </summary>
    public Result<decimal> GetMonthlyTotalCost()
    {
        var now = DateTimeOffset.UtcNow;
        var monthStart = new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero);

        var total = _dailyUsage.Values
            .Where(r => DateTimeOffset.Parse(r.Date) >= monthStart)
            .Sum(r => r.TotalCost);

        return Result<decimal>.Success(total);
    }

    /// <summary>
    /// 프로바이더별 비용 분석
    /// </summary>
    public Result<Dictionary<string, ProviderCostSummary>> GetCostByProvider(DateTimeOffset? from = null)
    {
        var startDate = from ?? DateTimeOffset.UtcNow.AddDays(-30);

        var summary = _usageHistory
            .Where(e => e.Timestamp >= startDate)
            .GroupBy(e => e.Provider)
            .ToDictionary(
                g => g.Key,
                g => new ProviderCostSummary(
                    Provider: g.Key,
                    TotalCost: g.Sum(e => e.Cost),
                    TotalTokens: g.Sum(e => e.TotalTokens),
                    RequestCount: g.Count(),
                    Models: g.GroupBy(e => e.Model)
                        .ToDictionary(m => m.Key, m => m.Sum(e => e.Cost))
                ));

        return Result<Dictionary<string, ProviderCostSummary>>.Success(summary);
    }

    /// <summary>
    /// 상세 사용 이력 조회
    /// </summary>
    public Result<List<UsageEvent>> GetUsageHistory(int limit = 100, string? provider = null)
    {
        var query = _usageHistory.AsEnumerable();

        if (!string.IsNullOrEmpty(provider))
            query = query.Where(e => e.Provider.Equals(provider, StringComparison.OrdinalIgnoreCase));

        var history = query
            .OrderByDescending(e => e.Timestamp)
            .Take(limit)
            .ToList();

        return Result<List<UsageEvent>>.Success(history);
    }

    #endregion

    #region Budget Management

    /// <summary>
    /// 예산 설정
    /// </summary>
    public Result<Unit> SetBudget(decimal dailyBudget, decimal monthlyBudget)
    {
        if (dailyBudget < 0 || monthlyBudget < 0)
            return Error.Validation("Budget must be non-negative");

        _dailyBudget = dailyBudget;
        _monthlyBudget = monthlyBudget;

        _logger.LogInformation("Budget set: ${Daily}/day, ${Monthly}/month", dailyBudget, monthlyBudget);

        return Result<Unit>.Success(Unit.Value);
    }

    /// <summary>
    /// 예산 상태 확인
    /// </summary>
    public Result<BudgetStatus> GetBudgetStatus()
    {
        var todayUsage = GetTodayUsage().Value;
        var monthlyTotal = GetMonthlyTotalCost().Value;

        var dailyPercentage = _dailyBudget > 0 ? todayUsage.TotalCost / _dailyBudget : 0;
        var monthlyPercentage = _monthlyBudget > 0 ? monthlyTotal / _monthlyBudget : 0;

        return Result<BudgetStatus>.Success(new BudgetStatus(
            DailyBudget: _dailyBudget,
            DailyUsed: todayUsage.TotalCost,
            DailyRemaining: Math.Max(0, _dailyBudget - todayUsage.TotalCost),
            DailyPercentage: dailyPercentage,
            MonthlyBudget: _monthlyBudget,
            MonthlyUsed: monthlyTotal,
            MonthlyRemaining: Math.Max(0, _monthlyBudget - monthlyTotal),
            MonthlyPercentage: monthlyPercentage,
            IsOverDailyBudget: todayUsage.TotalCost > _dailyBudget,
            IsOverMonthlyBudget: monthlyTotal > _monthlyBudget
        ));
    }

    private void CheckBudgetAlerts()
    {
        if (!_alertOnThreshold) return;

        var status = GetBudgetStatus().Value;

        if (status.DailyPercentage >= _alertThreshold && status.DailyPercentage < 1.0m)
        {
            _logger.LogWarning(
                "Daily budget alert: {Percentage:P0} used (${Used:F2}/${Budget:F2})",
                status.DailyPercentage, status.DailyUsed, status.DailyBudget);
        }

        if (status.IsOverDailyBudget)
        {
            _logger.LogError(
                "Daily budget exceeded! ${Used:F2}/${Budget:F2}",
                status.DailyUsed, status.DailyBudget);
        }

        if (status.MonthlyPercentage >= _alertThreshold && status.MonthlyPercentage < 1.0m)
        {
            _logger.LogWarning(
                "Monthly budget alert: {Percentage:P0} used (${Used:F2}/${Budget:F2})",
                status.MonthlyPercentage, status.MonthlyUsed, status.MonthlyBudget);
        }
    }

    #endregion

    #region Pricing Management

    /// <summary>
    /// 가격 정보 업데이트
    /// </summary>
    public Result<Unit> UpdatePricing(string provider, string model, decimal inputPricePerK, decimal outputPricePerK)
    {
        var key = $"{provider}:{model}";
        _pricing[key] = new ProviderPricing(provider, model, inputPricePerK, outputPricePerK);

        _logger.LogInformation(
            "Updated pricing for {Key}: input=${Input}/K, output=${Output}/K",
            key, inputPricePerK, outputPricePerK);

        return Result<Unit>.Success(Unit.Value);
    }

    /// <summary>
    /// 가격 정보 조회
    /// </summary>
    public Result<Dictionary<string, ProviderPricing>> GetAllPricing()
    {
        return Result<Dictionary<string, ProviderPricing>>.Success(
            _pricing.ToDictionary(p => p.Key, p => p.Value));
    }

    #endregion

    #region Cost Estimation

    /// <summary>
    /// 비용 추정
    /// </summary>
    public Result<decimal> EstimateCost(string provider, string model, int estimatedInputTokens, int estimatedOutputTokens)
    {
        var pricingKey = $"{provider}:{model}";
        var pricing = _pricing.GetValueOrDefault(pricingKey)
                   ?? _pricing.GetValueOrDefault($"{provider}:*");

        if (pricing == null)
            return Error.NotFound($"Pricing not found for {provider}/{model}");

        var cost = CalculateCost(pricing, estimatedInputTokens, estimatedOutputTokens);
        return Result<decimal>.Success(cost);
    }

    /// <summary>
    /// 예산 내에서 가능한 토큰 수 계산
    /// </summary>
    public Result<TokenBudget> CalculateTokenBudget(string provider, string model, decimal budget)
    {
        var pricingKey = $"{provider}:{model}";
        var pricing = _pricing.GetValueOrDefault(pricingKey)
                   ?? _pricing.GetValueOrDefault($"{provider}:*");

        if (pricing == null)
            return Error.NotFound($"Pricing not found for {provider}/{model}");

        // 입출력 비율 1:1 가정
        var avgPricePerK = (pricing.InputPricePerK + pricing.OutputPricePerK) / 2;
        var totalTokens = avgPricePerK > 0 ? (int)(budget / avgPricePerK * 1000) : int.MaxValue;

        return Result<TokenBudget>.Success(new TokenBudget(
            Provider: provider,
            Model: model,
            Budget: budget,
            EstimatedInputTokens: totalTokens / 2,
            EstimatedOutputTokens: totalTokens / 2,
            EstimatedTotalTokens: totalTokens
        ));
    }

    #endregion
}

#region Interfaces & Types

public interface ICostTrackingService
{
    Result<Unit> RecordUsage(string provider, string model, int inputTokens, int outputTokens, string? jobId = null, Dictionary<string, string>? metadata = null);
    Result<UsageRecord> GetTodayUsage();
    Result<List<UsageRecord>> GetUsageByDateRange(DateTimeOffset from, DateTimeOffset to);
    Result<decimal> GetMonthlyTotalCost();
    Result<Dictionary<string, ProviderCostSummary>> GetCostByProvider(DateTimeOffset? from = null);
    Result<List<UsageEvent>> GetUsageHistory(int limit = 100, string? provider = null);
    Result<Unit> SetBudget(decimal dailyBudget, decimal monthlyBudget);
    Result<BudgetStatus> GetBudgetStatus();
    Result<decimal> EstimateCost(string provider, string model, int estimatedInputTokens, int estimatedOutputTokens);
    Result<Dictionary<string, ProviderPricing>> GetAllPricing();
    Result<Unit> UpdatePricing(string provider, string model, decimal inputPricePerK, decimal outputPricePerK);
}

public record ProviderPricing(
    string Provider,
    string Model,
    decimal InputPricePerK,
    decimal OutputPricePerK
);

public record UsageEvent(
    Guid Id,
    DateTimeOffset Timestamp,
    string Provider,
    string Model,
    int InputTokens,
    int OutputTokens,
    int TotalTokens,
    decimal Cost,
    string? JobId,
    Dictionary<string, string> Metadata
);

public record UsageRecord(
    string Date,
    int InputTokens,
    int OutputTokens,
    int RequestCount,
    decimal TotalCost
);

public record ProviderCostSummary(
    string Provider,
    decimal TotalCost,
    int TotalTokens,
    int RequestCount,
    Dictionary<string, decimal> Models
);

public record BudgetStatus(
    decimal DailyBudget,
    decimal DailyUsed,
    decimal DailyRemaining,
    decimal DailyPercentage,
    decimal MonthlyBudget,
    decimal MonthlyUsed,
    decimal MonthlyRemaining,
    decimal MonthlyPercentage,
    bool IsOverDailyBudget,
    bool IsOverMonthlyBudget
);

public record TokenBudget(
    string Provider,
    string Model,
    decimal Budget,
    int EstimatedInputTokens,
    int EstimatedOutputTokens,
    int EstimatedTotalTokens
);

#endregion
