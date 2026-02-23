using LaboMax.CLI.Output;
using Spectre.Console;
using Spectre.Console.Cli;
using System.ComponentModel;
using System.Net.Http;

namespace LaboMax.CLI.Commands;

/// <summary>
/// 대화형 Agent 실행 명령어.
/// labomax run "목표" - OpenClaw 스타일의 자율 에이전트 실행
/// </summary>
public sealed class RunCommand : AsyncCommand<RunCommand.Settings>
{
    public sealed class Settings : CommandSettings
    {
        [CommandArgument(0, "[goal]")]
        [Description("달성할 목표 (예: \"보고서 작성해줘\")")]
        public string? Goal { get; set; }

        [CommandOption("-i|--interactive")]
        [Description("대화형 모드로 실행")]
        [DefaultValue(true)]
        public bool Interactive { get; set; } = true;

        [CommandOption("--auto-approve")]
        [Description("위험한 작업 자동 승인")]
        [DefaultValue(false)]
        public bool AutoApprove { get; set; } = false;

        [CommandOption("--max-steps")]
        [Description("최대 실행 단계 수")]
        [DefaultValue(50)]
        public int MaxSteps { get; set; } = 50;

        [CommandOption("--timeout")]
        [Description("타임아웃 (초)")]
        [DefaultValue(600)]
        public int TimeoutSeconds { get; set; } = 600;

        [CommandOption("--server")]
        [Description("LaboMax Core 서버 주소")]
        [DefaultValue("http://localhost:5000")]
        public string ServerUrl { get; set; } = "http://localhost:5000";

        [CommandOption("--dry-run")]
        [Description("실제 실행 없이 계획만 표시")]
        [DefaultValue(false)]
        public bool DryRun { get; set; } = false;

        [CommandOption("-v|--verbose")]
        [Description("상세 출력")]
        [DefaultValue(false)]
        public bool Verbose { get; set; } = false;
    }

    public override async Task<int> ExecuteAsync(CommandContext context, Settings settings)
    {
        using var renderer = new AgentRenderer();

        try
        {
            // 목표가 없으면 대화형으로 입력받음
            var goal = settings.Goal;
            if (string.IsNullOrWhiteSpace(goal))
            {
                if (settings.Interactive)
                {
                    goal = GetGoalInteractively(renderer);
                }
                else
                {
                    renderer.PrintError("목표를 지정해주세요. 예: labomax run \"보고서 작성\"");
                    return 1;
                }
            }

            // 세션 시작
            renderer.PrintSessionStart(goal);

            // Core 서버 연결 확인
            if (!await CheckServerConnectionAsync(settings.ServerUrl, renderer))
            {
                renderer.PrintError($"LaboMax Core 서버에 연결할 수 없습니다: {settings.ServerUrl}");
                renderer.PrintInfo("서버를 시작하려면: dotnet run --project src/LaboMax.Core");
                return 1;
            }

            renderer.PrintSuccess($"서버 연결됨: {settings.ServerUrl}");

            // 작업 실행
            var result = await ExecuteAgentSessionAsync(
                goal,
                settings,
                renderer,
                CancellationToken.None);

            return result ? 0 : 1;
        }
        catch (Exception ex)
        {
            renderer.PrintError("예상치 못한 오류 발생", ex);
            return -1;
        }
    }

    private static string GetGoalInteractively(AgentRenderer renderer)
    {
        AnsiConsole.Clear();
        AnsiConsole.Write(new FigletText("Labomaxx").Color(Color.Blue));
        AnsiConsole.MarkupLine("[dim]                                                      by Pedro[/]");
        AnsiConsole.WriteLine();
        AnsiConsole.Write(new Rule("[blue]Autonomous Agent[/]").RuleStyle("blue"));
        AnsiConsole.WriteLine();

        // 예시 표시
        var examples = new Panel(
            new Markup(
                "[dim]Examples:[/]\n" +
                "  [green]•[/] \"이 프로젝트의 README.md를 작성해줘\"\n" +
                "  [green]•[/] \"테스트 코드를 작성하고 실행해줘\"\n" +
                "  [green]•[/] \"보안 취약점을 찾아서 수정해줘\"\n" +
                "  [green]•[/] \"API 문서를 자동 생성해줘\"\n" +
                "  [green]•[/] \"git 커밋 메시지를 작성해줘\""))
            .Border(BoxBorder.Rounded)
            .BorderStyle(new Style(Color.Grey));

        AnsiConsole.Write(examples);
        AnsiConsole.WriteLine();

        return AnsiConsole.Prompt(
            new TextPrompt<string>("[green]?[/] 무엇을 도와드릴까요?")
                .PromptStyle("green")
                .ValidationErrorMessage("[red]목표를 입력해주세요[/]")
                .Validate(goal => !string.IsNullOrWhiteSpace(goal)));
    }

    private static async Task<bool> CheckServerConnectionAsync(string serverUrl, AgentRenderer renderer)
    {
        try
        {
            using var httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            var response = await httpClient.GetAsync($"{serverUrl}/health");
            return response.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    private static async Task<bool> ExecuteAgentSessionAsync(
        string goal,
        Settings settings,
        AgentRenderer renderer,
        CancellationToken ct)
    {
        var steps = new List<string>();
        var success = true;
        var summary = "";

        try
        {
            // 1. 플랜 생성
            await renderer.WithActionProgressAsync("Planning", async () =>
            {
                await Task.Delay(500, ct); // 시뮬레이션
            });

            // 플랜 단계 생성 (실제로는 LLM에서 받아옴)
            var planSteps = GeneratePlanSteps(goal);
            renderer.ShowPlan(planSteps);

            if (settings.DryRun)
            {
                renderer.PrintInfo("Dry-run 모드: 실제 실행 없이 계획만 표시됨");
                renderer.PrintSessionComplete(true, "계획 생성 완료 (dry-run)");
                return true;
            }

            // 사용자 확인
            if (!settings.AutoApprove)
            {
                var proceed = renderer.ConfirmUser("이 계획을 실행할까요?");
                if (!proceed)
                {
                    renderer.PrintInfo("사용자가 취소했습니다.");
                    return false;
                }
            }

            // 2. 각 단계 실행
            for (int i = 0; i < planSteps.Count && i < settings.MaxSteps; i++)
            {
                var step = planSteps[i];
                ct.ThrowIfCancellationRequested();

                // 액션 시작
                var (plugin, action, description) = ParsePlanStep(step);
                renderer.StartAction(action, plugin, description);

                // 위험한 작업 확인
                if (IsHighRiskAction(action) && !settings.AutoApprove)
                {
                    var approved = renderer.ConfirmUser($"[yellow]{action}[/]은(는) 위험한 작업입니다. 계속할까요?");
                    if (!approved)
                    {
                        renderer.ActionFailed("사용자가 거부함");
                        continue;
                    }
                }

                // 액션 실행
                try
                {
                    await renderer.WithActionProgressAsync(action, async () =>
                    {
                        // 실제로는 gRPC로 Core 서버 호출
                        await SimulateActionExecutionAsync(action, renderer, ct);
                    });

                    renderer.ActionSuccess($"Step {i + 1} 완료");
                    steps.Add($"✓ {step}");
                }
                catch (Exception ex)
                {
                    renderer.ActionFailed(ex.Message);
                    steps.Add($"✗ {step}: {ex.Message}");

                    // 실패 시 계속할지 확인
                    if (!settings.AutoApprove && i < planSteps.Count - 1)
                    {
                        var continueExec = renderer.ConfirmUser("오류가 발생했습니다. 계속 진행할까요?");
                        if (!continueExec)
                        {
                            success = false;
                            break;
                        }
                    }
                }
            }

            summary = $"총 {steps.Count}개 단계 실행됨\n" +
                     $"성공: {steps.Count(s => s.StartsWith("✓"))}개\n" +
                     $"실패: {steps.Count(s => s.StartsWith("✗"))}개";
        }
        catch (OperationCanceledException)
        {
            renderer.PrintWarning("작업이 취소되었습니다.");
            success = false;
            summary = "사용자 취소";
        }
        catch (Exception ex)
        {
            renderer.PrintError("실행 중 오류 발생", ex);
            success = false;
            summary = $"오류: {ex.Message}";
        }

        // 대화형 모드면 추가 작업 확인
        if (settings.Interactive && success)
        {
            AnsiConsole.WriteLine();
            var moreWork = renderer.ConfirmUser("추가 작업이 필요하신가요?");
            if (moreWork)
            {
                var newGoal = renderer.PromptUser("무엇을 더 도와드릴까요?");
                // 재귀적으로 새 세션 시작
                return await ExecuteAgentSessionAsync(newGoal, settings, renderer, ct);
            }
        }

        renderer.PrintSessionComplete(success, summary);
        return success;
    }

    private static List<string> GeneratePlanSteps(string goal)
    {
        // 실제로는 LLM에서 생성됨
        // 여기서는 목표에 따른 예시 플랜 반환
        var goalLower = goal.ToLowerInvariant();

        if (goalLower.Contains("readme") || goalLower.Contains("문서"))
        {
            return new List<string>
            {
                "FileSystem: 프로젝트 구조 분석",
                "Shell: git log 확인으로 변경 이력 파악",
                "FileSystem: 기존 README.md 확인",
                "LLM: README 내용 생성",
                "FileSystem: README.md 파일 작성"
            };
        }

        if (goalLower.Contains("test") || goalLower.Contains("테스트"))
        {
            return new List<string>
            {
                "FileSystem: 소스 코드 분석",
                "LLM: 테스트 케이스 설계",
                "FileSystem: 테스트 파일 생성",
                "Shell: dotnet test 실행",
                "LLM: 결과 분석 및 보고"
            };
        }

        if (goalLower.Contains("security") || goalLower.Contains("보안"))
        {
            return new List<string>
            {
                "FileSystem: 코드베이스 스캔",
                "LLM: OWASP Top 10 취약점 분석",
                "Database: SQL Injection 패턴 검색",
                "Shell: dotnet list package --vulnerable",
                "LLM: 보안 리포트 생성"
            };
        }

        // 기본 플랜
        return new List<string>
        {
            "FileSystem: 현재 디렉토리 분석",
            "LLM: 작업 계획 수립",
            "FileSystem/Shell: 필요한 작업 수행",
            "LLM: 결과 검증 및 요약"
        };
    }

    private static (string plugin, string action, string description) ParsePlanStep(string step)
    {
        var parts = step.Split(':', 2);
        if (parts.Length == 2)
        {
            return (parts[0].Trim(), parts[0].Trim(), parts[1].Trim());
        }
        return ("Agent", "Execute", step);
    }

    private static bool IsHighRiskAction(string action)
    {
        var highRiskKeywords = new[] { "delete", "remove", "drop", "truncate", "execute", "shell", "cmd", "powershell" };
        return highRiskKeywords.Any(k => action.Contains(k, StringComparison.OrdinalIgnoreCase));
    }

    private static async Task SimulateActionExecutionAsync(
        string action,
        AgentRenderer renderer,
        CancellationToken ct)
    {
        // 실제 구현에서는 gRPC를 통해 Core 서버 호출
        // 여기서는 시뮬레이션

        await Task.Delay(Random.Shared.Next(500, 2000), ct);

        // 도구 호출 시뮬레이션
        renderer.ShowToolCall(action, new Dictionary<string, object>
        {
            ["path"] = "./src",
            ["recursive"] = true
        });

        await Task.Delay(Random.Shared.Next(200, 500), ct);

        renderer.ShowToolResult("작업 완료됨", success: true);
    }
}

/// <summary>
/// 대화형 채팅 명령어
/// </summary>
public sealed class ChatCommand : AsyncCommand<ChatCommand.Settings>
{
    public sealed class Settings : CommandSettings
    {
        [CommandOption("--server")]
        [Description("LaboMax Core 서버 주소")]
        [DefaultValue("http://localhost:5000")]
        public string ServerUrl { get; set; } = "http://localhost:5000";

        [CommandOption("--model")]
        [Description("사용할 LLM 모델")]
        public string? Model { get; set; }
    }

    public override async Task<int> ExecuteAsync(CommandContext context, Settings settings)
    {
        using var renderer = new AgentRenderer();

        AnsiConsole.Clear();
        AnsiConsole.Write(new FigletText("Labomaxx").Color(Color.Cyan1));
        AnsiConsole.MarkupLine("[dim]                                                      by Pedro[/]");
        AnsiConsole.WriteLine();
        AnsiConsole.Write(new Rule("[cyan]Interactive Chat Mode[/]").RuleStyle("cyan"));
        AnsiConsole.WriteLine();

        AnsiConsole.MarkupLine("[dim]Type your message and press Enter. Type 'exit' to quit.[/]");
        AnsiConsole.MarkupLine("[dim]Use '/help' for available commands.[/]");
        AnsiConsole.WriteLine();

        while (true)
        {
            var input = AnsiConsole.Prompt(
                new TextPrompt<string>("[green]>[/] ")
                    .AllowEmpty());

            if (string.IsNullOrWhiteSpace(input))
                continue;

            if (input.Equals("exit", StringComparison.OrdinalIgnoreCase) ||
                input.Equals("quit", StringComparison.OrdinalIgnoreCase))
            {
                AnsiConsole.MarkupLine("[dim]Goodbye![/]");
                break;
            }

            if (input.StartsWith("/"))
            {
                HandleChatCommand(input, renderer);
                continue;
            }

            // LLM 응답 (시뮬레이션)
            await AnsiConsole.Status()
                .Spinner(Spinner.Known.Dots)
                .SpinnerStyle(Style.Parse("cyan"))
                .StartAsync("Thinking...", async ctx =>
                {
                    await Task.Delay(1000);
                });

            // 응답 출력
            var response = GenerateSimulatedResponse(input);
            renderer.PrintLlmResponse(response);
            AnsiConsole.WriteLine();
        }

        return 0;
    }

    private static void HandleChatCommand(string command, AgentRenderer renderer)
    {
        var parts = command.Split(' ', 2);
        var cmd = parts[0].ToLowerInvariant();

        switch (cmd)
        {
            case "/help":
                AnsiConsole.MarkupLine("[cyan]/help[/]    - 도움말 표시");
                AnsiConsole.MarkupLine("[cyan]/clear[/]   - 화면 지우기");
                AnsiConsole.MarkupLine("[cyan]/model[/]   - 현재 모델 정보");
                AnsiConsole.MarkupLine("[cyan]/history[/] - 대화 기록");
                AnsiConsole.MarkupLine("[cyan]/run[/]     - 에이전트 모드로 전환");
                break;

            case "/clear":
                AnsiConsole.Clear();
                break;

            case "/model":
                AnsiConsole.MarkupLine("[dim]Current model: qwen2.5 (Ollama)[/]");
                break;

            case "/history":
                AnsiConsole.MarkupLine("[dim]No history available (session just started)[/]");
                break;

            case "/run":
                AnsiConsole.MarkupLine("[yellow]Use 'labomax run \"goal\"' to start agent mode[/]");
                break;

            default:
                AnsiConsole.MarkupLine($"[red]Unknown command: {cmd}[/]");
                break;
        }
    }

    private static string GenerateSimulatedResponse(string input)
    {
        // 실제로는 LLM API 호출
        return $"이해했습니다. \"{input}\"에 대해 도움을 드리겠습니다.\n\n" +
               "무엇을 더 알고 싶으신가요?";
    }
}
