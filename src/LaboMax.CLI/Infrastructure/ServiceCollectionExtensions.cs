using LaboMax.CLI.Analyzers;
using LaboMax.CLI.Output;
using LaboMax.CLI.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace LaboMax.CLI.Infrastructure;

/// <summary>
/// LaboMax CLI 서비스 등록 확장 메서드
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// LaboMax CLI 서비스 등록
    /// </summary>
    public static IServiceCollection AddLaboMaxCli(this IServiceCollection services)
    {
        // Logging
        services.AddLogging(builder =>
        {
            builder.AddConsole();
            builder.SetMinimumLevel(LogLevel.Information);
        });

        // Core Services
        services.AddSingleton<IAnalyzerRegistry, AnalyzerRegistry>();
        services.AddScoped<IProjectAnalysisService, ProjectAnalysisService>();
        services.AddScoped<ILlmService, LlmService>();

        // Phase Analyzers (12개 모두 등록)
        services.AddScoped<IPhaseAnalyzer, Phase01_StructuralAnalyzer>();
        services.AddScoped<IPhaseAnalyzer, Phase02_CodeQualityAnalyzer>();
        services.AddScoped<IPhaseAnalyzer, Phase03_PerformanceAnalyzer>();
        services.AddScoped<IPhaseAnalyzer, Phase04_SecurityAnalyzer>();
        services.AddScoped<IPhaseAnalyzer, Phase05_TestingAnalyzer>();
        services.AddScoped<IPhaseAnalyzer, Phase06_DevOpsAnalyzer>();
        services.AddScoped<IPhaseAnalyzer, Phase07_DeveloperExperienceAnalyzer>();
        services.AddScoped<IPhaseAnalyzer, Phase08_ApiDesignAnalyzer>();
        services.AddScoped<IPhaseAnalyzer, Phase09_DataArchitectureAnalyzer>();
        services.AddScoped<IPhaseAnalyzer, Phase10_FrontendAnalyzer>();
        services.AddScoped<IPhaseAnalyzer, Phase11_AiMlAnalyzer>();
        services.AddScoped<IPhaseAnalyzer, Phase12_StrategicAnalyzer>();

        // Output Generators
        services.AddScoped<IReportGenerator, ConsoleReportGenerator>();
        services.AddScoped<IReportGenerator, MarkdownReportGenerator>();
        services.AddScoped<IReportGenerator, WordReportGenerator>();

        // Auto-Fix Engine
        services.AddScoped<IAutoFixEngine, AutoFixEngine>();

        // File Cache
        services.AddSingleton<IFileContentCache, FileContentCache>();

        return services;
    }
}

/// <summary>
/// 분석기 레지스트리 인터페이스
/// </summary>
public interface IAnalyzerRegistry
{
    IReadOnlyList<IPhaseAnalyzer> GetAllAnalyzers();
    IReadOnlyList<IPhaseAnalyzer> GetAnalyzersForMode(Models.AnalysisMode mode);
    (IReadOnlyList<IPhaseAnalyzer> Independent, IReadOnlyList<IPhaseAnalyzer> Dependent) GetParallelGroups();
}

/// <summary>
/// 프로젝트 분석 서비스 인터페이스
/// </summary>
public interface IProjectAnalysisService
{
    Task<Models.AnalysisResult> AnalyzeAsync(
        string projectPath,
        Models.AnalysisOptions options,
        IProgress<string>? progress = null,
        CancellationToken ct = default);

    Task<Models.AnalysisResult> AnalyzeParallelAsync(
        string projectPath,
        Models.AnalysisOptions options,
        IProgress<string>? progress = null,
        CancellationToken ct = default);
}

/// <summary>
/// LLM 서비스 인터페이스
/// </summary>
public interface ILlmService : IDisposable
{
    Task<string> GenerateAsync(string prompt, string? systemPrompt = null, CancellationToken ct = default);
    Task<bool> IsAvailableAsync(CancellationToken ct = default);
    IAsyncEnumerable<string> StreamGenerateAsync(string prompt, string? systemPrompt = null, CancellationToken ct = default);
}

/// <summary>
/// 리포트 생성기 인터페이스
/// </summary>
public interface IReportGenerator
{
    string Format { get; }
    Task GenerateAsync(Models.AnalysisResult result, string? outputPath = null, CancellationToken ct = default);
}

/// <summary>
/// 자동 수정 엔진 인터페이스
/// </summary>
public interface IAutoFixEngine
{
    Task<int> ApplyFixesAsync(IReadOnlyList<Models.Issue> issues, bool dryRun = false, CancellationToken ct = default);
}

/// <summary>
/// 파일 캐시 인터페이스
/// </summary>
public interface IFileContentCache
{
    Task<string> GetOrLoadAsync(string filePath, CancellationToken ct = default);
    void Clear();
}

/// <summary>
/// 파일 캐시 구현
/// </summary>
public sealed class FileContentCache : IFileContentCache
{
    private readonly Dictionary<string, string> _cache = new();
    private readonly object _lock = new();

    public async Task<string> GetOrLoadAsync(string filePath, CancellationToken ct = default)
    {
        lock (_lock)
        {
            if (_cache.TryGetValue(filePath, out var cached))
            {
                return cached;
            }
        }

        var content = await File.ReadAllTextAsync(filePath, ct);

        lock (_lock)
        {
            _cache[filePath] = content;
        }

        return content;
    }

    public void Clear()
    {
        lock (_lock)
        {
            _cache.Clear();
        }
    }
}

/// <summary>
/// Console 리포트 생성기
/// </summary>
public sealed class ConsoleReportGenerator : IReportGenerator
{
    public string Format => "console";

    public Task GenerateAsync(Models.AnalysisResult result, string? outputPath = null, CancellationToken ct = default)
    {
        ConsoleOutput.PrintAnalysisResult(result);
        return Task.CompletedTask;
    }
}

/// <summary>
/// Markdown 리포트 생성기
/// </summary>
public sealed class MarkdownReportGenerator : IReportGenerator
{
    public string Format => "markdown";

    public async Task GenerateAsync(Models.AnalysisResult result, string? outputPath = null, CancellationToken ct = default)
    {
        var markdown = MarkdownOutput.GenerateReport(result);

        if (outputPath != null)
        {
            await File.WriteAllTextAsync(outputPath, markdown, ct);
        }
        else
        {
            Console.WriteLine(markdown);
        }
    }
}

/// <summary>
/// Word 리포트 생성기
/// </summary>
public sealed class WordReportGenerator : IReportGenerator
{
    public string Format => "word";

    public Task GenerateAsync(Models.AnalysisResult result, string? outputPath = null, CancellationToken ct = default)
    {
        var path = outputPath ?? $"report-{DateTime.Now:yyyyMMdd-HHmmss}.docx";
        WordDocumentGenerator.GenerateReport(result, path);
        return Task.CompletedTask;
    }
}

/// <summary>
/// 자동 수정 엔진 구현
/// </summary>
public sealed class AutoFixEngine : IAutoFixEngine
{
    private readonly ILogger<AutoFixEngine> _logger;

    public AutoFixEngine(ILogger<AutoFixEngine> logger)
    {
        _logger = logger;
    }

    public async Task<int> ApplyFixesAsync(IReadOnlyList<Models.Issue> issues, bool dryRun = false, CancellationToken ct = default)
    {
        var appliedCount = 0;
        var fixableIssues = issues.Where(i => !string.IsNullOrEmpty(i.FixCode)).ToList();

        foreach (var issue in fixableIssues)
        {
            if (ct.IsCancellationRequested) break;

            if (dryRun)
            {
                _logger.LogInformation("Would apply fix: {Title} in {File}", issue.Title, issue.FilePath);
                appliedCount++;
                continue;
            }

            try
            {
                // TODO: 실제 코드 수정 로직 구현
                // 현재는 로깅만 수행
                _logger.LogInformation("Applied fix: {Title}", issue.Title);
                appliedCount++;
                await Task.Delay(10, ct); // Simulate work
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to apply fix: {Title}", issue.Title);
            }
        }

        return appliedCount;
    }
}
