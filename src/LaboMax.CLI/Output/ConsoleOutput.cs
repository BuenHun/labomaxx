using LaboMax.CLI.Models;
using Spectre.Console;

namespace LaboMax.CLI.Output;

/// <summary>
/// 콘솔 출력 포맷터 - Spectre.Console 기반 리치 출력
/// </summary>
public static class ConsoleOutput
{
    /// <summary>
    /// 분석 결과를 콘솔에 출력
    /// </summary>
    public static void PrintAnalysisResult(AnalysisResult result)
    {
        AnsiConsole.Clear();

        // 헤더
        var header = new FigletText("LaboMax")
            .Color(Color.Blue);
        AnsiConsole.Write(header);

        AnsiConsole.Write(new Rule("[blue]Code Review Report[/]").RuleStyle("blue"));
        AnsiConsole.WriteLine();

        // 프로젝트 정보
        var infoPanel = new Panel(
            new Markup($"[bold]Project:[/] {result.ProjectName}\n" +
                      $"[bold]Path:[/] {result.ProjectPath}\n" +
                      $"[bold]Files:[/] {result.TotalFiles:N0} files, {result.TotalLines:N0} lines\n" +
                      $"[bold]Duration:[/] {result.Duration.TotalSeconds:F1}s"))
            .Header("[bold yellow]Project Info[/]")
            .Border(BoxBorder.Rounded);

        AnsiConsole.Write(infoPanel);
        AnsiConsole.WriteLine();

        // Phase 결과 테이블
        var table = new Table()
            .Border(TableBorder.Rounded)
            .AddColumn(new TableColumn("[bold]Phase[/]").Centered())
            .AddColumn(new TableColumn("[bold]Grade[/]").Centered())
            .AddColumn(new TableColumn("[bold red]Critical[/]").Centered())
            .AddColumn(new TableColumn("[bold yellow]Major[/]").Centered())
            .AddColumn(new TableColumn("[bold green]Minor[/]").Centered())
            .AddColumn(new TableColumn("[bold cyan]Quick Wins[/]").Centered());

        foreach (var phase in result.Phases)
        {
            var gradeColor = GetGradeColor(phase.Grade);
            table.AddRow(
                $"[bold]{phase.PhaseNumber}. {phase.PhaseName}[/]",
                $"[{gradeColor}]{phase.Grade.ToDisplayString()}[/]",
                phase.CriticalCount > 0 ? $"[red]{phase.CriticalCount}[/]" : "[dim]0[/]",
                phase.MajorCount > 0 ? $"[yellow]{phase.MajorCount}[/]" : "[dim]0[/]",
                phase.MinorCount > 0 ? $"[green]{phase.MinorCount}[/]" : "[dim]0[/]",
                phase.QuickWinCount > 0 ? $"[cyan]{phase.QuickWinCount}[/]" : "[dim]0[/]"
            );
        }

        AnsiConsole.Write(table);
        AnsiConsole.WriteLine();

        // 종합 결과
        var overallColor = GetOverallGradeColor(result.OverallGrade);
        var readinessEmoji = result.ProductionReadiness switch
        {
            ProductionReadiness.Ready => "[green]READY[/]",
            ProductionReadiness.NeedsWork => "[yellow]NEEDS WORK[/]",
            ProductionReadiness.NotReady => "[red]NOT READY[/]",
            _ => "?"
        };

        var summaryPanel = new Panel(
            new Markup($"[bold]Overall Grade:[/] [{overallColor}]{result.OverallGrade.ToDisplayString()}[/]\n" +
                      $"[bold]Production Ready:[/] {readinessEmoji}\n" +
                      $"[bold]Tech Debt:[/] {result.TechDebtLevel}\n" +
                      $"[bold]Issues:[/] {result.CriticalCount} critical, {result.MajorCount} major, {result.MinorCount} minor"))
            .Header("[bold green]Summary[/]")
            .Border(BoxBorder.Double);

        AnsiConsole.Write(summaryPanel);
        AnsiConsole.WriteLine();

        // 우선순위 액션
        if (result.TopPriorityActions.Count > 0)
        {
            AnsiConsole.Write(new Rule("[yellow]Top Priority Actions[/]").RuleStyle("yellow"));

            var actionTable = new Table()
                .Border(TableBorder.Simple)
                .AddColumn(new TableColumn("[bold]#[/]").Centered())
                .AddColumn(new TableColumn("[bold]Action[/]"))
                .AddColumn(new TableColumn("[bold]Impact[/]"))
                .AddColumn(new TableColumn("[bold]Effort[/]"));

            foreach (var action in result.TopPriorityActions)
            {
                actionTable.AddRow(
                    $"[bold]{action.Priority}[/]",
                    action.Action,
                    action.Impact,
                    action.Effort
                );
            }

            AnsiConsole.Write(actionTable);
            AnsiConsole.WriteLine();
        }

        // 강점
        var allStrengths = result.Phases.SelectMany(p => p.Strengths).Distinct().Take(10).ToList();
        if (allStrengths.Count > 0)
        {
            AnsiConsole.Write(new Rule("[green]Strengths[/]").RuleStyle("green"));

            foreach (var strength in allStrengths)
            {
                AnsiConsole.MarkupLine($"  [green][[OK]][/] {strength}");
            }
            AnsiConsole.WriteLine();
        }

        // Critical 이슈 상세
        var criticalIssues = result.Phases
            .SelectMany(p => p.Issues.Where(i => i.Severity == IssueSeverity.Critical))
            .Take(5)
            .ToList();

        if (criticalIssues.Count > 0)
        {
            AnsiConsole.Write(new Rule("[red]Critical Issues[/]").RuleStyle("red"));

            foreach (var issue in criticalIssues)
            {
                var issuePanel = new Panel(
                    new Markup($"[bold]{issue.Description}[/]\n\n" +
                              $"[dim]File:[/] {issue.FilePath}\n" +
                              (issue.SuggestedFix != null ? $"[dim]Fix:[/] {issue.SuggestedFix}" : "")))
                    .Header($"[red][[CRITICAL]] {issue.Title}[/]")
                    .Border(BoxBorder.Rounded)
                    .BorderStyle(new Style(Color.Red));

                AnsiConsole.Write(issuePanel);
            }
        }

        // 완료 메시지
        AnsiConsole.WriteLine();
        AnsiConsole.Write(new Rule().RuleStyle("dim"));
        AnsiConsole.MarkupLine($"[dim]Analysis completed at {result.AnalyzedAt:yyyy-MM-dd HH:mm:ss}[/]");
    }

    /// <summary>
    /// 진행 상황 표시
    /// </summary>
    public static async Task<T> WithProgressAsync<T>(
        string title,
        Func<ProgressContext, Task<T>> action)
    {
        return await AnsiConsole.Progress()
            .AutoRefresh(true)
            .AutoClear(false)
            .HideCompleted(false)
            .Columns(new ProgressColumn[]
            {
                new TaskDescriptionColumn(),
                new ProgressBarColumn(),
                new PercentageColumn(),
                new SpinnerColumn()
            })
            .StartAsync(action);
    }

    /// <summary>
    /// 상태 표시
    /// </summary>
    public static async Task<T> WithStatusAsync<T>(
        string status,
        Func<StatusContext, Task<T>> action)
    {
        return await AnsiConsole.Status()
            .Spinner(Spinner.Known.Dots)
            .SpinnerStyle(Style.Parse("blue"))
            .StartAsync(status, action);
    }

    /// <summary>
    /// 에러 메시지 출력
    /// </summary>
    public static void PrintError(string message, Exception? ex = null)
    {
        AnsiConsole.MarkupLine($"[red][[ERROR]][/] {message}");
        if (ex != null)
        {
            AnsiConsole.WriteException(ex, ExceptionFormats.ShortenPaths);
        }
    }

    /// <summary>
    /// 성공 메시지 출력
    /// </summary>
    public static void PrintSuccess(string message)
    {
        AnsiConsole.MarkupLine($"[green][[OK]][/] {message}");
    }

    /// <summary>
    /// 경고 메시지 출력
    /// </summary>
    public static void PrintWarning(string message)
    {
        AnsiConsole.MarkupLine($"[yellow][[WARN]][/] {message}");
    }

    /// <summary>
    /// 정보 메시지 출력
    /// </summary>
    public static void PrintInfo(string message)
    {
        AnsiConsole.MarkupLine($"[blue][[INFO]][/] {message}");
    }

    private static string GetGradeColor(Grade grade) => grade switch
    {
        Grade.APlus or Grade.A => "green",
        Grade.AMinus or Grade.BPlus => "lime",
        Grade.B or Grade.BMinus => "yellow",
        Grade.CPlus or Grade.C => "orange3",
        Grade.CMinus or Grade.DPlus => "darkorange",
        Grade.D => "red",
        Grade.F => "red bold",
        _ => "white"
    };

    private static string GetOverallGradeColor(OverallGrade grade) => grade switch
    {
        OverallGrade.SPlus or OverallGrade.S => "blue bold",
        OverallGrade.APlus or OverallGrade.A => "green bold",
        OverallGrade.AMinus or OverallGrade.BPlus => "green",
        OverallGrade.B or OverallGrade.BMinus => "yellow",
        OverallGrade.CPlus or OverallGrade.C => "orange3",
        OverallGrade.CMinus or OverallGrade.D => "red",
        OverallGrade.F => "red bold",
        _ => "white"
    };
}
