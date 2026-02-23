using LaboMax.Core.Orchestration;
using LaboMax.Core.Services;
using LaboMax.Shared;
using LaboMax.Shared.Interfaces;
using LaboMax.Shared.Models;
using Microsoft.AspNetCore.Mvc;
using System.Text.Json;

namespace LaboMax.Core.Api;

/// <summary>
/// 대시보드 API 컨트롤러.
/// 모니터링, 통계, 설정 관리 API 제공.
/// </summary>
[ApiController]
[Route("api/[controller]")]
[Produces("application/json")]
public class DashboardController : ControllerBase
{
    private readonly ICostTrackingService _costService;
    private readonly IDurableQueue _queue;
    private readonly IHealthMonitor _healthMonitor;
    private readonly ILogger<DashboardController> _logger;

    public DashboardController(
        ICostTrackingService costService,
        IDurableQueue queue,
        IHealthMonitor healthMonitor,
        ILogger<DashboardController> logger)
    {
        _costService = costService;
        _queue = queue;
        _healthMonitor = healthMonitor;
        _logger = logger;
    }

    #region Overview

    /// <summary>
    /// 대시보드 개요 정보
    /// </summary>
    [HttpGet("overview")]
    [ProducesResponseType(typeof(DashboardOverview), 200)]
    public async Task<IActionResult> GetOverview(CancellationToken ct)
    {
        var todayUsage = _costService.GetTodayUsage();
        var budgetStatus = _costService.GetBudgetStatus();
        var jobStats = await _queue.GetStatsAsync("jobs", ct);

        var overview = new DashboardOverview(
            TodayCost: todayUsage.Value.TotalCost,
            TodayRequests: todayUsage.Value.RequestCount,
            TodayTokens: todayUsage.Value.InputTokens + todayUsage.Value.OutputTokens,
            BudgetUsedPercent: budgetStatus.Value.DailyPercentage * 100,
            ActiveJobs: jobStats.Value.ProcessingCount,
            PendingJobs: jobStats.Value.PendingCount,
            CompletedJobsToday: jobStats.Value.CompletedCount,
            FailedJobsToday: jobStats.Value.FailedCount,
            SystemStatus: "Healthy",
            LastUpdated: DateTimeOffset.UtcNow
        );

        return Ok(overview);
    }

    #endregion

    #region Cost & Usage

    /// <summary>
    /// 비용 통계 조회
    /// </summary>
    [HttpGet("costs")]
    [ProducesResponseType(typeof(CostStatistics), 200)]
    public IActionResult GetCostStatistics([FromQuery] int days = 30)
    {
        var from = DateTimeOffset.UtcNow.AddDays(-days);
        var usageByDate = _costService.GetUsageByDateRange(from, DateTimeOffset.UtcNow);
        var byProvider = _costService.GetCostByProvider(from);
        var budgetStatus = _costService.GetBudgetStatus();

        var stats = new CostStatistics(
            TotalCost: usageByDate.Value.Sum(r => r.TotalCost),
            TotalTokens: usageByDate.Value.Sum(r => r.InputTokens + r.OutputTokens),
            TotalRequests: usageByDate.Value.Sum(r => r.RequestCount),
            DailyBreakdown: usageByDate.Value,
            ProviderBreakdown: byProvider.Value,
            Budget: budgetStatus.Value,
            Period: new DateRange(from, DateTimeOffset.UtcNow)
        );

        return Ok(stats);
    }

    /// <summary>
    /// 사용 이력 조회
    /// </summary>
    [HttpGet("usage/history")]
    [ProducesResponseType(typeof(List<UsageEvent>), 200)]
    public IActionResult GetUsageHistory(
        [FromQuery] int limit = 100,
        [FromQuery] string? provider = null)
    {
        var history = _costService.GetUsageHistory(limit, provider);
        return Ok(history.Value);
    }

    /// <summary>
    /// 예산 설정
    /// </summary>
    [HttpPost("budget")]
    [ProducesResponseType(200)]
    public IActionResult SetBudget([FromBody] BudgetRequest request)
    {
        var result = _costService.SetBudget(request.DailyBudget, request.MonthlyBudget);
        return result.IsSuccess ? Ok() : BadRequest(result.Error.Message);
    }

    #endregion

    #region Jobs

    /// <summary>
    /// 작업 목록 조회
    /// </summary>
    [HttpGet("jobs")]
    [ProducesResponseType(typeof(DashboardJobListResponse), 200)]
    public async Task<IActionResult> GetJobs(
        [FromQuery] JobStatus? status = null,
        [FromQuery] int limit = 50,
        CancellationToken ct = default)
    {
        var jobs = await _queue.GetJobsByStatusAsync(status ?? JobStatus.Pending, limit, ct);

        return Ok(new DashboardJobListResponse(
            Jobs: jobs.Value,
            TotalCount: jobs.Value.Count,
            Status: status
        ));
    }

    /// <summary>
    /// 특정 작업 상세 조회
    /// </summary>
    [HttpGet("jobs/{jobId}")]
    [ProducesResponseType(typeof(Job), 200)]
    [ProducesResponseType(404)]
    public async Task<IActionResult> GetJob(string jobId, CancellationToken ct)
    {
        var job = await _queue.GetJobAsync(jobId, ct);

        if (job.IsFailure || job.Value == null)
            return NotFound();

        return Ok(job.Value);
    }

    /// <summary>
    /// 작업 취소
    /// </summary>
    [HttpPost("jobs/{jobId}/cancel")]
    [ProducesResponseType(200)]
    [ProducesResponseType(404)]
    public async Task<IActionResult> CancelJob(string jobId, CancellationToken ct)
    {
        var result = await _queue.FailAsync(jobId, "Cancelled by user", retry: false, ct);
        return result.IsSuccess ? Ok() : NotFound();
    }

    /// <summary>
    /// 작업 통계
    /// </summary>
    [HttpGet("jobs/stats")]
    [ProducesResponseType(typeof(QueueStats), 200)]
    public async Task<IActionResult> GetJobStats(CancellationToken ct)
    {
        var stats = await _queue.GetStatsAsync("jobs", ct);
        return Ok(stats.Value);
    }

    #endregion

    #region System Health

    /// <summary>
    /// 시스템 상태 조회
    /// </summary>
    [HttpGet("health")]
    [ProducesResponseType(typeof(SystemHealth), 200)]
    public IActionResult GetHealth()
    {
        var health = new SystemHealth(
            Status: "Healthy",
            Uptime: GetUptime(),
            Version: "1.0.0",
            Components: new Dictionary<string, ComponentHealth>
            {
                ["Database"] = new ComponentHealth("Healthy", null),
                ["LLM Gateway"] = new ComponentHealth("Healthy", null),
                ["Plugin Host"] = new ComponentHealth("Healthy", null),
                ["Queue"] = new ComponentHealth("Healthy", null)
            },
            Metrics: new SystemMetrics(
                CpuUsage: GetCpuUsage(),
                MemoryUsageMb: GetMemoryUsage(),
                ActiveConnections: 0,
                QueueDepth: 0
            )
        );

        return Ok(health);
    }

    /// <summary>
    /// 리소스 상태 확인
    /// </summary>
    [HttpGet("health/resources")]
    [ProducesResponseType(typeof(Dictionary<string, bool>), 200)]
    public async Task<IActionResult> GetResourceHealth(CancellationToken ct)
    {
        var circuitBreakers = await _healthMonitor.GetAllCircuitBreakersAsync(ct);
        var resources = new Dictionary<string, bool>();

        foreach (var resourceName in new[] { "ollama", "openai", "anthropic", "database" })
        {
            var cb = circuitBreakers.FirstOrDefault(c =>
                c.ServiceName.Equals(resourceName, StringComparison.OrdinalIgnoreCase));
            resources[resourceName] = cb == null || cb.State != CircuitState.Open;
        }

        return Ok(resources);
    }

    #endregion

    #region Plugins

    /// <summary>
    /// 플러그인 목록 조회
    /// </summary>
    [HttpGet("plugins")]
    [ProducesResponseType(typeof(List<DashboardPluginInfo>), 200)]
    public IActionResult GetPlugins()
    {
        // 실제 구현에서는 PluginManager에서 가져옴
        var plugins = new List<DashboardPluginInfo>
        {
            new("labomax.filesystem", "FileSystem", "1.0.0", true),
            new("labomax.browser", "Browser", "1.0.0", true),
            new("labomax.shell", "Shell", "1.0.0", true),
            new("labomax.email", "Email", "1.0.0", true),
            new("labomax.database", "Database", "1.0.0", true),
            new("labomax.git", "Git", "1.0.0", true),
            new("labomax.http", "HTTP", "1.0.0", true),
            new("labomax.ocr", "OCR", "1.0.0", true),
            new("labomax.webhook", "Webhook", "1.0.0", true),
            new("labomax.media", "Media", "1.0.0", true)
        };

        return Ok(plugins);
    }

    #endregion

    #region Configuration

    /// <summary>
    /// 설정 조회
    /// </summary>
    [HttpGet("config")]
    [ProducesResponseType(typeof(ConfigurationSummary), 200)]
    public IActionResult GetConfiguration()
    {
        var config = new ConfigurationSummary(
            DefaultLlmProvider: "ollama",
            DefaultModel: "qwen2.5",
            RagEnabled: true,
            ZeroTrustEnabled: true,
            MaxConcurrentJobs: 5,
            DefaultTimeout: 300,
            Plugins: 10
        );

        return Ok(config);
    }

    /// <summary>
    /// LLM 가격 정보 조회
    /// </summary>
    [HttpGet("config/pricing")]
    [ProducesResponseType(typeof(Dictionary<string, ProviderPricing>), 200)]
    public IActionResult GetPricing()
    {
        var pricing = _costService.GetAllPricing();
        return Ok(pricing.Value);
    }

    /// <summary>
    /// LLM 가격 정보 업데이트
    /// </summary>
    [HttpPut("config/pricing")]
    [ProducesResponseType(200)]
    public IActionResult UpdatePricing([FromBody] PricingUpdateRequest request)
    {
        var result = _costService.UpdatePricing(
            request.Provider,
            request.Model,
            request.InputPricePerK,
            request.OutputPricePerK);

        return result.IsSuccess ? Ok() : BadRequest(result.Error.Message);
    }

    #endregion

    #region Helpers

    private static TimeSpan GetUptime()
    {
        return DateTime.UtcNow - System.Diagnostics.Process.GetCurrentProcess().StartTime.ToUniversalTime();
    }

    private static double GetCpuUsage()
    {
        // 간단한 CPU 사용량 추정
        return Random.Shared.NextDouble() * 30; // 실제 구현 필요
    }

    private static long GetMemoryUsage()
    {
        return System.Diagnostics.Process.GetCurrentProcess().WorkingSet64 / 1024 / 1024;
    }

    #endregion
}

#region DTOs

public record DashboardOverview(
    decimal TodayCost,
    int TodayRequests,
    int TodayTokens,
    decimal BudgetUsedPercent,
    int ActiveJobs,
    int PendingJobs,
    int CompletedJobsToday,
    int FailedJobsToday,
    string SystemStatus,
    DateTimeOffset LastUpdated
);

public record CostStatistics(
    decimal TotalCost,
    int TotalTokens,
    int TotalRequests,
    List<UsageRecord> DailyBreakdown,
    Dictionary<string, ProviderCostSummary> ProviderBreakdown,
    BudgetStatus Budget,
    DateRange Period
);

public record DateRange(DateTimeOffset From, DateTimeOffset To);

public record BudgetRequest(decimal DailyBudget, decimal MonthlyBudget);

public record DashboardJobListResponse(
    IReadOnlyList<Job> Jobs,
    int TotalCount,
    JobStatus? Status
);

public record SystemHealth(
    string Status,
    TimeSpan Uptime,
    string Version,
    Dictionary<string, ComponentHealth> Components,
    SystemMetrics Metrics
);

public record ComponentHealth(string Status, string? Error);

public record SystemMetrics(
    double CpuUsage,
    long MemoryUsageMb,
    int ActiveConnections,
    int QueueDepth
);

public record DashboardPluginInfo(string Id, string Name, string Version, bool Enabled);

public record ConfigurationSummary(
    string DefaultLlmProvider,
    string DefaultModel,
    bool RagEnabled,
    bool ZeroTrustEnabled,
    int MaxConcurrentJobs,
    int DefaultTimeout,
    int Plugins
);

public record PricingUpdateRequest(
    string Provider,
    string Model,
    decimal InputPricePerK,
    decimal OutputPricePerK
);

#endregion
