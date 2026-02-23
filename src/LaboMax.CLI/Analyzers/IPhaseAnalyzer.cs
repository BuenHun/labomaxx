using LaboMax.CLI.Models;

namespace LaboMax.CLI.Analyzers;

/// <summary>
/// Phase 분석기 인터페이스
/// </summary>
public interface IPhaseAnalyzer
{
    /// <summary>Phase 번호 (1-12)</summary>
    int PhaseNumber { get; }

    /// <summary>Phase 이름</summary>
    string PhaseName { get; }

    /// <summary>Phase 설명</summary>
    string Description { get; }

    /// <summary>
    /// 분석 수행
    /// </summary>
    Task<PhaseResult> AnalyzeAsync(AnalysisContext context, CancellationToken ct = default);
}

/// <summary>
/// Phase 분석기 기본 클래스
/// </summary>
public abstract class PhaseAnalyzerBase : IPhaseAnalyzer
{
    public abstract int PhaseNumber { get; }
    public abstract string PhaseName { get; }
    public abstract string Description { get; }

    public async Task<PhaseResult> AnalyzeAsync(AnalysisContext context, CancellationToken ct = default)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();

        var issues = new List<Issue>();
        var strengths = new List<string>();

        await AnalyzeCoreAsync(context, issues, strengths, ct);

        sw.Stop();

        var grade = CalculateGrade(issues);

        return new PhaseResult
        {
            PhaseNumber = PhaseNumber,
            PhaseName = PhaseName,
            Grade = grade,
            Issues = issues,
            Strengths = strengths,
            Duration = sw.Elapsed
        };
    }

    /// <summary>
    /// 핵심 분석 로직 - 하위 클래스에서 구현
    /// </summary>
    protected abstract Task AnalyzeCoreAsync(
        AnalysisContext context,
        List<Issue> issues,
        List<string> strengths,
        CancellationToken ct);

    /// <summary>
    /// 이슈 기반 등급 계산
    /// </summary>
    protected virtual Grade CalculateGrade(IReadOnlyList<Issue> issues)
    {
        var score = 100;

        foreach (var issue in issues)
        {
            score -= issue.Severity switch
            {
                IssueSeverity.Critical => 15,
                IssueSeverity.Major => 8,
                IssueSeverity.Minor => 3,
                IssueSeverity.Info => 0,
                _ => 0
            };
        }

        return GradeExtensions.FromScore(Math.Max(0, score));
    }

    /// <summary>
    /// Issue 생성 헬퍼
    /// </summary>
    protected Issue CreateIssue(
        string title,
        string description,
        IssueSeverity severity,
        IssueCategory category,
        string filePath = "",
        int? lineNumber = null,
        string? codeSnippet = null,
        string? suggestedFix = null,
        string? fixCode = null,
        bool isQuickWin = false)
    {
        return new Issue
        {
            Id = $"{GetType().Name}-{Guid.NewGuid():N}"[..16],
            Title = title,
            Description = description,
            Severity = severity,
            Category = category,
            FilePath = filePath,
            LineNumber = lineNumber,
            CodeSnippet = codeSnippet,
            SuggestedFix = suggestedFix,
            FixCode = fixCode,
            IsQuickWin = isQuickWin
        };
    }
}
