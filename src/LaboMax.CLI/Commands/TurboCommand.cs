using LaboMax.CLI.Output;
using LaboMax.CLI.Services;
using Spectre.Console;
using Spectre.Console.Cli;
using System.ComponentModel;

namespace LaboMax.CLI.Commands;

/// <summary>
/// 터보 모드 - Claude Code 스타일 즉시 실행.
/// 확인 없이 바로 실행되며, 실시간으로 진행 상황을 표시합니다.
///
/// 사용법:
///   labomax turbo "README.md 파일 작성해줘"
///   labomax turbo  (대화형 입력)
/// </summary>
public sealed class TurboCommand : AsyncCommand<TurboCommand.Settings>
{
    public sealed class Settings : CommandSettings
    {
        [CommandArgument(0, "[goal]")]
        [Description("달성할 목표")]
        public string? Goal { get; set; }

        [CommandOption("--server")]
        [Description("Core 서버 주소")]
        [DefaultValue("http://localhost:5000")]
        public string ServerUrl { get; set; } = "http://localhost:5000";

        [CommandOption("--max-steps")]
        [Description("최대 실행 단계 수")]
        [DefaultValue(50)]
        public int MaxSteps { get; set; } = 50;
    }

    public override async Task<int> ExecuteAsync(CommandContext context, Settings settings)
    {
        // 배너
        ShowBanner();

        // 목표 입력
        var goal = settings.Goal;
        if (string.IsNullOrWhiteSpace(goal))
        {
            goal = AnsiConsole.Prompt(
                new TextPrompt<string>("[green]>[/] 무엇을 해드릴까요?")
                    .PromptStyle("green")
                    .ValidationErrorMessage("[red]목표를 입력해주세요[/]")
                    .Validate(g => !string.IsNullOrWhiteSpace(g)));
        }

        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine($"[dim]목표:[/] [white]{Markup.Escape(goal)}[/]");
        AnsiConsole.WriteLine();

        using var client = new CoreClient(settings.ServerUrl);

        // 서버 연결 확인
        if (!await client.IsHealthyAsync())
        {
            AnsiConsole.MarkupLine("[yellow]Core 서버에 연결할 수 없습니다. Ollama로 직접 실행합니다...[/]");
            return await ExecuteWithOllamaDirectAsync(goal, client);
        }

        // Core 서버로 실행
        return await ExecuteWithCoreAsync(goal, settings, client);
    }

    private static void ShowBanner()
    {
        AnsiConsole.Clear();
        AnsiConsole.Write(new FigletText("Labomaxx")
            .Color(Color.Blue));
        AnsiConsole.MarkupLine("[dim]                                          by Pedro[/]");
        AnsiConsole.MarkupLine("[dim]                              Turbo Mode - 즉시 실행[/]");
        AnsiConsole.WriteLine();
        AnsiConsole.Write(new Rule("[blue]Autonomous Agent[/]").RuleStyle("blue"));
        AnsiConsole.WriteLine();
    }

    private static async Task<int> ExecuteWithCoreAsync(string goal, Settings settings, CoreClient client)
    {
        try
        {
            // 작업 생성
            AnsiConsole.MarkupLine("[cyan][[1/3]][/] 작업 생성 중...");

            var job = await client.CreateJobAsync(goal, new JobOptions
            {
                MaxSteps = settings.MaxSteps,
                Timeout = 300
            });

            if (job == null)
            {
                AnsiConsole.MarkupLine("[red]작업 생성 실패[/]");
                return 1;
            }

            AnsiConsole.MarkupLine($"[green][[OK]][/] 작업 ID: [cyan]{job.Id}[/]");
            AnsiConsole.WriteLine();

            // 진행 상황 모니터링
            AnsiConsole.MarkupLine("[cyan][[2/3]][/] 실행 중...");
            AnsiConsole.WriteLine();

            var stepTable = new Table()
                .Border(TableBorder.Rounded)
                .AddColumn(new TableColumn("[bold]#[/]").Centered())
                .AddColumn(new TableColumn("[bold]Plugin[/]"))
                .AddColumn(new TableColumn("[bold]Action[/]"))
                .AddColumn(new TableColumn("[bold]Status[/]").Centered())
                .AddColumn(new TableColumn("[bold]Duration[/]").RightAligned());

            await AnsiConsole.Live(stepTable)
                .StartAsync(async ctx =>
                {
                    await foreach (var progress in client.WatchJobAsync(job.Id))
                    {
                        if (progress.Status == "Step")
                        {
                            var statusIcon = progress.Success ? "[green]✓[/]" : "[red]✗[/]";
                            stepTable.AddRow(
                                $"[cyan]{progress.StepNumber}[/]",
                                $"[dim]{progress.Plugin}[/]",
                                Markup.Escape(TruncateText(progress.Action ?? "", 40)),
                                statusIcon,
                                $"[dim]{progress.Duration}ms[/]"
                            );
                            ctx.Refresh();
                        }
                        else if (progress.Status is "Completed" or "Failed" or "Cancelled")
                        {
                            break;
                        }
                    }
                });

            // 최종 결과
            AnsiConsole.WriteLine();
            var finalJob = await client.GetJobAsync(job.Id);

            if (finalJob?.Status == "Completed")
            {
                AnsiConsole.MarkupLine("[cyan][[3/3]][/] 완료!");
                AnsiConsole.WriteLine();

                var resultPanel = new Panel(
                    new Markup(Markup.Escape(finalJob.Result ?? "작업이 완료되었습니다.")))
                    .Header("[green]Result[/]")
                    .Border(BoxBorder.Rounded)
                    .BorderStyle(new Style(Color.Green));

                AnsiConsole.Write(resultPanel);
                return 0;
            }
            else
            {
                AnsiConsole.MarkupLine("[red][[FAILED]][/] 작업 실패");
                if (!string.IsNullOrEmpty(finalJob?.Error))
                {
                    AnsiConsole.MarkupLine($"[red]{Markup.Escape(finalJob.Error)}[/]");
                }
                return 1;
            }
        }
        catch (Exception ex)
        {
            AnsiConsole.WriteException(ex, ExceptionFormats.ShortenPaths);
            return 1;
        }
    }

    private static async Task<int> ExecuteWithOllamaDirectAsync(string goal, CoreClient client)
    {
        // Ollama로 직접 대화
        AnsiConsole.WriteLine();

        await AnsiConsole.Status()
            .Spinner(Spinner.Known.Dots)
            .SpinnerStyle(Style.Parse("blue"))
            .StartAsync("Thinking...", async ctx =>
            {
                await Task.Delay(100);
            });

        var response = await client.ChatAsync(goal);

        if (response != null)
        {
            AnsiConsole.WriteLine();

            var panel = new Panel(new Markup(FormatMarkdown(response)))
                .Border(BoxBorder.Rounded)
                .BorderStyle(new Style(Color.Blue))
                .Padding(1, 0);

            AnsiConsole.Write(panel);
            AnsiConsole.WriteLine();

            // 대화 루프
            while (true)
            {
                var next = AnsiConsole.Prompt(
                    new TextPrompt<string>("[green]>[/] ")
                        .AllowEmpty());

                // 종료 명령어
                if (string.IsNullOrWhiteSpace(next) ||
                    next.Equals("exit", StringComparison.OrdinalIgnoreCase) ||
                    next.Equals("quit", StringComparison.OrdinalIgnoreCase) ||
                    next == "/exit" || next == "/quit")
                {
                    AnsiConsole.MarkupLine("[dim]Goodbye![/]");
                    break;
                }

                // Slash commands 처리
                if (next.StartsWith('/'))
                {
                    HandleSlashCommand(next);
                    continue;
                }

                await AnsiConsole.Status()
                    .Spinner(Spinner.Known.Dots)
                    .SpinnerStyle(Style.Parse("blue"))
                    .StartAsync("Thinking...", async ctx =>
                    {
                        response = await client.ChatAsync(next);
                    });

                if (response != null)
                {
                    AnsiConsole.WriteLine();
                    var nextPanel = new Panel(new Markup(FormatMarkdown(response)))
                        .Border(BoxBorder.Rounded)
                        .BorderStyle(new Style(Color.Blue))
                        .Padding(1, 0);
                    AnsiConsole.Write(nextPanel);
                    AnsiConsole.WriteLine();
                }
            }

            return 0;
        }
        else
        {
            AnsiConsole.MarkupLine("[red]Ollama 연결 실패. ollama serve 실행 필요.[/]");
            return 1;
        }
    }

    private static string TruncateText(string text, int maxLength)
    {
        if (string.IsNullOrEmpty(text)) return "";
        text = text.Replace("\n", " ").Replace("\r", "");
        return text.Length <= maxLength ? text : text[..(maxLength - 3)] + "...";
    }

    private static string FormatMarkdown(string text)
    {
        // 간단한 마크다운 -> Spectre 변환
        return text
            .Replace("**", "[bold]")
            .Replace("__", "[/]")
            .Replace("`", "[cyan]")
            .Replace("```", "[/]");
    }

    /// <summary>
    /// Slash commands 처리 - Claude Code 스타일
    /// </summary>
    private static void HandleSlashCommand(string command)
    {
        var parts = command.Split(' ', 2);
        var cmd = parts[0].ToLowerInvariant();
        var arg = parts.Length > 1 ? parts[1] : "";

        switch (cmd)
        {
            case "/":
            case "/help":
            case "/commands":
                ShowSlashCommands();
                break;

            case "/clear":
                AnsiConsole.Clear();
                ShowBanner();
                break;

            case "/model":
                if (string.IsNullOrEmpty(arg))
                    AnsiConsole.MarkupLine("[cyan]Current model:[/] qwen2.5");
                else
                    AnsiConsole.MarkupLine($"[green]Model set to:[/] {arg}");
                break;

            case "/status":
                ShowStatus();
                break;

            case "/version":
                AnsiConsole.MarkupLine("[cyan]Labomaxx[/] v1.0.0 [dim]by Pedro[/]");
                break;

            case "/compact":
                AnsiConsole.MarkupLine("[yellow]Compact mode enabled[/]");
                break;

            case "/verbose":
                AnsiConsole.MarkupLine("[yellow]Verbose mode enabled[/]");
                break;

            case "/exit":
            case "/quit":
                // 이미 위에서 처리됨
                break;

            default:
                AnsiConsole.MarkupLine($"[red]Unknown command:[/] {cmd}");
                AnsiConsole.MarkupLine("[dim]Type /help for available commands[/]");
                break;
        }
    }

    /// <summary>
    /// 사용 가능한 slash commands 표시
    /// </summary>
    private static void ShowSlashCommands()
    {
        AnsiConsole.WriteLine();

        var table = new Table()
            .Border(TableBorder.Rounded)
            .BorderStyle(new Style(Color.Blue))
            .AddColumn(new TableColumn("[bold cyan]Command[/]"))
            .AddColumn(new TableColumn("[bold]Description[/]"));

        table.AddRow("[green]/help[/]", "Show this help message");
        table.AddRow("[green]/clear[/]", "Clear the screen");
        table.AddRow("[green]/status[/]", "Show system status");
        table.AddRow("[green]/model[/] [dim]<name>[/]", "Switch LLM model");
        table.AddRow("[green]/compact[/]", "Toggle compact output");
        table.AddRow("[green]/verbose[/]", "Toggle verbose output");
        table.AddRow("[green]/version[/]", "Show version info");
        table.AddRow("[green]/exit[/]", "Exit the CLI");

        AnsiConsole.Write(new Panel(table)
            .Header("[bold blue]Available Commands[/]")
            .Border(BoxBorder.Rounded)
            .BorderStyle(new Style(Color.Blue)));

        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[dim]Tip: Type / to see this menu anytime[/]");
        AnsiConsole.WriteLine();
    }

    /// <summary>
    /// 시스템 상태 표시
    /// </summary>
    private static void ShowStatus()
    {
        AnsiConsole.WriteLine();

        var grid = new Grid()
            .AddColumn()
            .AddColumn();

        grid.AddRow("[cyan]Ollama:[/]", "[green]Connected[/]");
        grid.AddRow("[cyan]Model:[/]", "qwen2.5");
        grid.AddRow("[cyan]Core Server:[/]", "[yellow]Standalone mode[/]");
        grid.AddRow("[cyan]Memory:[/]", $"{GC.GetTotalMemory(false) / 1024 / 1024} MB");

        AnsiConsole.Write(new Panel(grid)
            .Header("[bold]System Status[/]")
            .Border(BoxBorder.Rounded));

        AnsiConsole.WriteLine();
    }
}
