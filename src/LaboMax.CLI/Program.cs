using LaboMax.CLI.Commands;
using LaboMax.CLI.Output;
using Spectre.Console;
using Spectre.Console.Cli;

namespace LaboMax.CLI;

/// <summary>
/// LaboMax CLI - Silicon Valley S-Grade Code Intelligence Tool
/// </summary>
public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        // 배너 출력 (인자 없이 실행 시)
        if (args.Length == 0)
        {
            PrintBanner();
            PrintUsage();
            return 0;
        }

        var app = new CommandApp();

        app.Configure(config =>
        {
            config.SetApplicationName("labomax");
            config.SetApplicationVersion("1.0.0");

            // 코드 리뷰 명령어
            config.AddCommand<ReviewCommand>("review")
                .WithDescription("12단계 코드 리뷰 수행")
                .WithExample("review", ".")
                .WithExample("review", ".", "--quick")
                .WithExample("review", ".", "--security", "--output", "markdown");

            // QA Fortress 명령어
            config.AddCommand<QaCommand>("qa")
                .WithDescription("QA Fortress - 12단계 테스트 분석")
                .WithExample("qa", ".")
                .WithExample("qa", ".", "--gen-tests");

            // 전체 감사 명령어
            config.AddCommand<AuditCommand>("audit")
                .WithDescription("전체 감사 + Word 리포트 생성")
                .WithExample("audit", ".")
                .WithExample("audit", ".", "--fix");

            // 사용법 문서 생성
            config.AddCommand<DocsCommand>("docs")
                .WithDescription("사용법 Word 문서 생성")
                .WithExample("docs", "-o", "guide.docx");

            // Agent 실행 명령어
            config.AddCommand<RunCommand>("run")
                .WithDescription("자율 에이전트 실행")
                .WithExample("run", "\"README.md 작성해줘\"")
                .WithExample("run", "--interactive")
                .WithExample("run", "\"테스트 실행\"", "--auto-approve");

            // 대화형 채팅
            config.AddCommand<ChatCommand>("chat")
                .WithDescription("대화형 채팅 모드")
                .WithExample("chat")
                .WithExample("chat", "--model", "llama3.2");

            // Turbo 모드 - Claude Code 스타일 즉시 실행
            config.AddCommand<TurboCommand>("turbo")
                .WithDescription("터보 모드 - 확인 없이 즉시 실행")
                .WithExample("turbo", "\"README.md 작성해줘\"")
                .WithExample("turbo");
        });

        try
        {
            return await app.RunAsync(args);
        }
        catch (Exception ex)
        {
            ConsoleOutput.PrintError("명령 실행 중 오류 발생", ex);
            return -1;
        }
    }

    private static void PrintBanner()
    {
        AnsiConsole.Write(new FigletText("LaboMax CLI")
            .Color(Color.Blue));

        AnsiConsole.MarkupLine("[dim]Silicon Valley S-Grade Code Intelligence Tool[/]");
        AnsiConsole.MarkupLine("[dim]Version 1.0.0[/]");
        AnsiConsole.WriteLine();
    }

    private static void PrintUsage()
    {
        var table = new Table()
            .Border(TableBorder.Rounded)
            .AddColumn(new TableColumn("[bold]Command[/]"))
            .AddColumn(new TableColumn("[bold]Description[/]"))
            .AddColumn(new TableColumn("[bold]Example[/]"));

        table.AddRow(
            "[green]review[/]",
            "12단계 코드 리뷰",
            "[dim]labomax review . --quick[/]"
        );

        table.AddRow(
            "[cyan]qa[/]",
            "QA Fortress 테스트 분석",
            "[dim]labomax qa . --gen-tests[/]"
        );

        table.AddRow(
            "[yellow]audit[/]",
            "전체 감사 + Word 리포트",
            "[dim]labomax audit . --fix[/]"
        );

        table.AddRow(
            "[magenta]docs[/]",
            "사용법 문서 생성",
            "[dim]labomax docs -o guide.docx[/]"
        );

        table.AddRow(
            "[blue]run[/]",
            "자율 에이전트 실행",
            "[dim]labomax run \"목표\"[/]"
        );

        table.AddRow(
            "[aqua]chat[/]",
            "대화형 채팅 모드",
            "[dim]labomax chat[/]"
        );

        table.AddRow(
            "[red bold]turbo[/]",
            "터보 모드 - 즉시 실행",
            "[dim]labomax turbo \"목표\"[/]"
        );

        AnsiConsole.Write(new Panel(table)
            .Header("[bold]Available Commands[/]")
            .Border(BoxBorder.Rounded));

        AnsiConsole.WriteLine();

        // 빠른 시작 예제
        AnsiConsole.Write(new Panel(
            new Markup(
                "[bold]Quick Start:[/]\n\n" +
                "[green]# 현재 디렉토리 빠른 분석[/]\n" +
                "labomax review . --quick\n\n" +
                "[green]# 전체 분석 + Markdown 리포트[/]\n" +
                "labomax review . --full --output markdown --out report.md\n\n" +
                "[green]# 보안 집중 분석[/]\n" +
                "labomax review . --security\n\n" +
                "[green]# 전체 감사 + Word 리포트[/]\n" +
                "labomax audit .\n\n" +
                "[green]# 사용법 문서 생성[/]\n" +
                "labomax docs -o 사용가이드.docx"
            ))
            .Header("[bold yellow]Examples[/]")
            .Border(BoxBorder.Double));

        AnsiConsole.WriteLine();

        // 분석 Phase 설명
        AnsiConsole.Write(new Panel(
            new Markup(
                "[bold]12-Phase Analysis Framework:[/]\n\n" +
                "[blue]Phase 1:[/] Structure - 아키텍처 및 구조\n" +
                "[blue]Phase 2:[/] Code Quality - SOLID, 코드 스멜\n" +
                "[blue]Phase 3:[/] Performance - 성능 및 확장성\n" +
                "[blue]Phase 4:[/] Security - OWASP Top 10\n" +
                "[blue]Phase 5:[/] Testing - 테스트 커버리지\n" +
                "[blue]Phase 6:[/] DevOps - CI/CD, Docker\n" +
                "[dim]...[/]"
            ))
            .Header("[bold cyan]Analysis Phases[/]")
            .Border(BoxBorder.Rounded));

        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[dim]Use 'labomax <command> --help' for more information about a command.[/]");
    }
}
