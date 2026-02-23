using System.Text;
using LaboMax.CLI.Models;

namespace LaboMax.CLI.Output;

/// <summary>
/// Markdown 리포트 생성기
/// </summary>
public static class MarkdownOutput
{
    /// <summary>
    /// 분석 결과를 Markdown으로 변환
    /// </summary>
    public static string GenerateReport(AnalysisResult result)
    {
        var sb = new StringBuilder();

        // 헤더
        sb.AppendLine("# LaboMax Code Review Report");
        sb.AppendLine();
        sb.AppendLine($"> Generated: {result.AnalyzedAt:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine();

        // 프로젝트 정보
        sb.AppendLine("## Project Info");
        sb.AppendLine();
        sb.AppendLine("| Item | Value |");
        sb.AppendLine("|------|-------|");
        sb.AppendLine($"| Project | {result.ProjectName} |");
        sb.AppendLine($"| Path | `{result.ProjectPath}` |");
        sb.AppendLine($"| Files | {result.TotalFiles:N0} |");
        sb.AppendLine($"| Lines | {result.TotalLines:N0} |");
        sb.AppendLine($"| Duration | {result.Duration.TotalSeconds:F1}s |");
        sb.AppendLine();

        // 종합 결과
        sb.AppendLine("## Summary");
        sb.AppendLine();
        sb.AppendLine($"**Overall Grade**: {GetGradeEmoji(result.OverallGrade)} **{result.OverallGrade.ToDisplayString()}**");
        sb.AppendLine();
        sb.AppendLine($"**Production Ready**: {GetReadinessEmoji(result.ProductionReadiness)} {result.ProductionReadiness}");
        sb.AppendLine();
        sb.AppendLine($"**Tech Debt Level**: {result.TechDebtLevel}");
        sb.AppendLine();

        // Phase 결과 테이블
        sb.AppendLine("## Phase Results");
        sb.AppendLine();
        sb.AppendLine("| Phase | Grade | Critical | Major | Minor | Quick Wins |");
        sb.AppendLine("|-------|-------|----------|-------|-------|------------|");

        foreach (var phase in result.Phases)
        {
            sb.AppendLine($"| {phase.PhaseNumber}. {phase.PhaseName} | {phase.Grade.ToDisplayString()} | {phase.CriticalCount} | {phase.MajorCount} | {phase.MinorCount} | {phase.QuickWinCount} |");
        }
        sb.AppendLine();

        // 우선순위 액션
        if (result.TopPriorityActions.Count > 0)
        {
            sb.AppendLine("## Top Priority Actions");
            sb.AppendLine();

            foreach (var action in result.TopPriorityActions)
            {
                sb.AppendLine($"{action.Priority}. **{action.Action}**");
                sb.AppendLine($"   - Impact: {action.Impact}");
                sb.AppendLine($"   - Effort: {action.Effort}");
                sb.AppendLine();
            }
        }

        // 강점
        var allStrengths = result.Phases.SelectMany(p => p.Strengths).Distinct().ToList();
        if (allStrengths.Count > 0)
        {
            sb.AppendLine("## Strengths");
            sb.AppendLine();
            foreach (var strength in allStrengths)
            {
                sb.AppendLine($"- :white_check_mark: {strength}");
            }
            sb.AppendLine();
        }

        // 각 Phase 상세
        sb.AppendLine("## Detailed Analysis");
        sb.AppendLine();

        foreach (var phase in result.Phases)
        {
            sb.AppendLine($"### Phase {phase.PhaseNumber}: {phase.PhaseName}");
            sb.AppendLine();
            sb.AppendLine($"**Grade**: {phase.Grade.ToDisplayString()} | **Duration**: {phase.Duration.TotalMilliseconds:F0}ms");
            sb.AppendLine();

            if (phase.Strengths.Count > 0)
            {
                sb.AppendLine("#### Strengths");
                foreach (var strength in phase.Strengths)
                {
                    sb.AppendLine($"- {strength}");
                }
                sb.AppendLine();
            }

            if (phase.Issues.Count > 0)
            {
                sb.AppendLine("#### Issues");
                sb.AppendLine();

                // Critical
                var critical = phase.Issues.Where(i => i.Severity == IssueSeverity.Critical).ToList();
                if (critical.Count > 0)
                {
                    sb.AppendLine("**Critical** :red_circle:");
                    foreach (var issue in critical)
                    {
                        AppendIssue(sb, issue);
                    }
                    sb.AppendLine();
                }

                // Major
                var major = phase.Issues.Where(i => i.Severity == IssueSeverity.Major).ToList();
                if (major.Count > 0)
                {
                    sb.AppendLine("**Major** :yellow_circle:");
                    foreach (var issue in major)
                    {
                        AppendIssue(sb, issue);
                    }
                    sb.AppendLine();
                }

                // Minor
                var minor = phase.Issues.Where(i => i.Severity == IssueSeverity.Minor).ToList();
                if (minor.Count > 0)
                {
                    sb.AppendLine("**Minor** :green_circle:");
                    foreach (var issue in minor)
                    {
                        AppendIssue(sb, issue);
                    }
                    sb.AppendLine();
                }
            }

            sb.AppendLine("---");
            sb.AppendLine();
        }

        // 푸터
        sb.AppendLine("## About");
        sb.AppendLine();
        sb.AppendLine("Generated by **LaboMax CLI** - Silicon Valley S-Grade Code Intelligence Tool");
        sb.AppendLine();
        sb.AppendLine("```");
        sb.AppendLine("labomax review <path> [--full|--quick|--security|--performance]");
        sb.AppendLine("```");

        return sb.ToString();
    }

    private static void AppendIssue(StringBuilder sb, Issue issue)
    {
        sb.AppendLine($"- **{issue.Title}**");
        sb.AppendLine($"  - {issue.Description}");
        if (!string.IsNullOrEmpty(issue.FilePath))
        {
            sb.AppendLine($"  - File: `{issue.FilePath}`{(issue.LineNumber.HasValue ? $":{issue.LineNumber}" : "")}");
        }
        if (!string.IsNullOrEmpty(issue.SuggestedFix))
        {
            sb.AppendLine($"  - Fix: {issue.SuggestedFix}");
        }
        if (!string.IsNullOrEmpty(issue.FixCode))
        {
            sb.AppendLine($"  ```csharp");
            sb.AppendLine($"  {issue.FixCode.Replace("\n", "\n  ")}");
            sb.AppendLine($"  ```");
        }
    }

    private static string GetGradeEmoji(OverallGrade grade) => grade switch
    {
        OverallGrade.SPlus or OverallGrade.S => ":star2:",
        OverallGrade.APlus or OverallGrade.A => ":star:",
        OverallGrade.AMinus or OverallGrade.BPlus or OverallGrade.B => ":ok:",
        OverallGrade.BMinus or OverallGrade.CPlus or OverallGrade.C => ":warning:",
        _ => ":x:"
    };

    private static string GetReadinessEmoji(ProductionReadiness readiness) => readiness switch
    {
        ProductionReadiness.Ready => ":green_circle:",
        ProductionReadiness.NeedsWork => ":yellow_circle:",
        ProductionReadiness.NotReady => ":red_circle:",
        _ => ":question:"
    };

    /// <summary>
    /// Markdown 파일로 저장
    /// </summary>
    public static async Task SaveAsync(AnalysisResult result, string outputPath, CancellationToken ct = default)
    {
        var markdown = GenerateReport(result);
        await File.WriteAllTextAsync(outputPath, markdown, ct);
    }
}
