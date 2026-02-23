using Spectre.Console;
using System.Globalization;
using System.Text;

namespace LaboMax.CLI.Output;

/// <summary>
/// Agent 실행 상태를 실시간으로 렌더링하는 클래스.
/// OpenClaw 스타일의 리치 터미널 출력 제공.
/// </summary>
public sealed class AgentRenderer : IDisposable
{
    private readonly StringBuilder _streamBuffer = new();
    private readonly List<AgentAction> _actions = new();
    private readonly object _lock = new();
    private string _currentPhase = "Initializing";
    private int _stepCount = 0;
    private int _tokenCount = 0;
    private DateTime _startTime;
    private bool _isStreaming = false;

    /// <summary>
    /// 현재 스트리밍 중인지 여부
    /// </summary>
    public bool IsStreaming => _isStreaming;

    public AgentRenderer()
    {
        _startTime = DateTime.Now;
    }

    /// <summary>
    /// 에이전트 세션 시작 배너 출력
    /// </summary>
    public void PrintSessionStart(string goal)
    {
        AnsiConsole.Clear();

        // 로고
        AnsiConsole.Write(new FigletText("Labomaxx")
            .Color(Color.Blue));
        AnsiConsole.MarkupLine("[dim]                                                    by Pedro[/]");
        AnsiConsole.WriteLine();

        AnsiConsole.Write(new Rule("[blue]Autonomous Agent Session[/]").RuleStyle("blue"));
        AnsiConsole.WriteLine();

        // 목표 표시
        var goalPanel = new Panel(
            new Markup($"[bold white]{Markup.Escape(goal)}[/]"))
            .Header("[bold green]Goal[/]")
            .Border(BoxBorder.Rounded)
            .BorderStyle(new Style(Color.Green));

        AnsiConsole.Write(goalPanel);
        AnsiConsole.WriteLine();

        // 상태 표시줄
        AnsiConsole.Write(new Rule("[dim]Agent is thinking...[/]").RuleStyle("dim"));
        AnsiConsole.WriteLine();
    }

    /// <summary>
    /// 사고 과정 시작
    /// </summary>
    public void StartThinking(string phase)
    {
        lock (_lock)
        {
            _currentPhase = phase;
        }

        AnsiConsole.Status()
            .Spinner(Spinner.Known.Dots)
            .SpinnerStyle(Style.Parse("blue"))
            .Start($"[blue]{phase}[/]", ctx =>
            {
                // 이 컨텍스트는 별도로 업데이트됨
            });
    }

    /// <summary>
    /// 스트리밍 토큰 추가
    /// </summary>
    public void AppendStreamToken(string token)
    {
        lock (_lock)
        {
            _streamBuffer.Append(token);
            _tokenCount++;
            _isStreaming = true;
        }

        // 실시간 출력 (한 줄씩)
        Console.Write(token);
    }

    /// <summary>
    /// 스트리밍 완료
    /// </summary>
    public void EndStream()
    {
        lock (_lock)
        {
            _isStreaming = false;
            if (_streamBuffer.Length > 0)
            {
                Console.WriteLine();
                _streamBuffer.Clear();
            }
        }
    }

    /// <summary>
    /// 액션 시작 표시
    /// </summary>
    public void StartAction(string actionName, string plugin, string description)
    {
        _stepCount++;
        var action = new AgentAction
        {
            StepNumber = _stepCount,
            ActionName = actionName,
            Plugin = plugin,
            Description = description,
            StartTime = DateTime.Now,
            Status = ActionStatus.Running
        };

        lock (_lock)
        {
            _actions.Add(action);
        }

        AnsiConsole.WriteLine();
        AnsiConsole.Write(new Rule($"[yellow]Step {_stepCount}: {actionName}[/]").RuleStyle("yellow").LeftJustified());

        var actionPanel = new Panel(
            new Markup($"[bold]Plugin:[/] [cyan]{plugin}[/]\n" +
                      $"[bold]Action:[/] {Markup.Escape(description)}"))
            .Border(BoxBorder.Rounded)
            .BorderStyle(new Style(Color.Yellow));

        AnsiConsole.Write(actionPanel);
    }

    /// <summary>
    /// 액션 진행 상태 업데이트
    /// </summary>
    public async Task WithActionProgressAsync(string actionName, Func<Task> action)
    {
        await AnsiConsole.Status()
            .Spinner(Spinner.Known.Dots12)
            .SpinnerStyle(Style.Parse("yellow"))
            .StartAsync($"[yellow]Executing {actionName}...[/]", async ctx =>
            {
                await action();
            });
    }

    /// <summary>
    /// 액션 성공 표시
    /// </summary>
    public void ActionSuccess(string result)
    {
        lock (_lock)
        {
            if (_actions.Count > 0)
            {
                var lastAction = _actions[^1];
                lastAction.Status = ActionStatus.Success;
                lastAction.EndTime = DateTime.Now;
                lastAction.Result = result;
            }
        }

        AnsiConsole.MarkupLine($"[green][[SUCCESS]][/] {Markup.Escape(TruncateResult(result))}");
    }

    /// <summary>
    /// 액션 실패 표시
    /// </summary>
    public void ActionFailed(string error)
    {
        lock (_lock)
        {
            if (_actions.Count > 0)
            {
                var lastAction = _actions[^1];
                lastAction.Status = ActionStatus.Failed;
                lastAction.EndTime = DateTime.Now;
                lastAction.Error = error;
            }
        }

        AnsiConsole.MarkupLine($"[red][[FAILED]][/] {Markup.Escape(error)}");
    }

    /// <summary>
    /// 도구 호출 표시
    /// </summary>
    public void ShowToolCall(string toolName, Dictionary<string, object> parameters)
    {
        var paramStr = string.Join(", ", parameters.Select(p => $"{p.Key}={FormatValue(p.Value)}"));

        AnsiConsole.Markup($"  [dim]>[/] [cyan]{toolName}[/]");
        if (!string.IsNullOrEmpty(paramStr))
        {
            AnsiConsole.MarkupLine($"[dim]({Markup.Escape(TruncateResult(paramStr, 60))})[/]");
        }
        else
        {
            AnsiConsole.WriteLine();
        }
    }

    /// <summary>
    /// 도구 결과 표시
    /// </summary>
    public void ShowToolResult(string result, bool success = true)
    {
        var color = success ? "green" : "red";
        var icon = success ? "✓" : "✗";
        AnsiConsole.MarkupLine($"  [dim]<[/] [{color}]{icon}[/] [dim]{Markup.Escape(TruncateResult(result, 80))}[/]");
    }

    /// <summary>
    /// 플랜 표시
    /// </summary>
    public void ShowPlan(List<string> steps)
    {
        AnsiConsole.WriteLine();
        AnsiConsole.Write(new Rule("[magenta]Execution Plan[/]").RuleStyle("magenta"));

        var table = new Table()
            .Border(TableBorder.Rounded)
            .AddColumn(new TableColumn("[bold]#[/]").Centered())
            .AddColumn(new TableColumn("[bold]Step[/]"));

        for (int i = 0; i < steps.Count; i++)
        {
            table.AddRow($"[cyan]{i + 1}[/]", Markup.Escape(steps[i]));
        }

        AnsiConsole.Write(table);
        AnsiConsole.WriteLine();
    }

    /// <summary>
    /// 사용자 입력 요청
    /// </summary>
    public string PromptUser(string question)
    {
        AnsiConsole.WriteLine();
        return AnsiConsole.Prompt(
            new TextPrompt<string>($"[yellow]?[/] {question}")
                .PromptStyle("green"));
    }

    /// <summary>
    /// 사용자 확인 요청
    /// </summary>
    public bool ConfirmUser(string question)
    {
        AnsiConsole.WriteLine();
        return AnsiConsole.Confirm($"[yellow]?[/] {question}");
    }

    /// <summary>
    /// 선택지 표시
    /// </summary>
    public string SelectOption(string title, IEnumerable<string> options)
    {
        AnsiConsole.WriteLine();
        return AnsiConsole.Prompt(
            new SelectionPrompt<string>()
                .Title($"[yellow]?[/] {title}")
                .PageSize(10)
                .AddChoices(options));
    }

    /// <summary>
    /// 진행 상황 바 표시
    /// </summary>
    public async Task WithProgressAsync(string title, int totalSteps, Func<Action<int, string>, Task> action)
    {
        await AnsiConsole.Progress()
            .AutoRefresh(true)
            .AutoClear(false)
            .HideCompleted(false)
            .Columns(new ProgressColumn[]
            {
                new TaskDescriptionColumn(),
                new ProgressBarColumn(),
                new PercentageColumn(),
                new RemainingTimeColumn(),
                new SpinnerColumn()
            })
            .StartAsync(async ctx =>
            {
                var task = ctx.AddTask($"[green]{title}[/]", maxValue: totalSteps);

                await action((step, desc) =>
                {
                    task.Increment(1);
                    task.Description = $"[green]{desc}[/]";
                });
            });
    }

    /// <summary>
    /// 세션 완료 표시
    /// </summary>
    public void PrintSessionComplete(bool success, string summary)
    {
        var elapsed = DateTime.Now - _startTime;

        AnsiConsole.WriteLine();
        AnsiConsole.Write(new Rule().RuleStyle("dim"));
        AnsiConsole.WriteLine();

        // 결과 요약
        var statusColor = success ? "green" : "red";
        var statusText = success ? "COMPLETED" : "FAILED";
        var statusEmoji = success ? "✓" : "✗";

        var summaryPanel = new Panel(
            new Markup($"[bold]Status:[/] [{statusColor}]{statusEmoji} {statusText}[/]\n" +
                      $"[bold]Steps:[/] {_stepCount}\n" +
                      $"[bold]Tokens:[/] {_tokenCount:N0}\n" +
                      $"[bold]Duration:[/] {elapsed:mm\\:ss\\.ff}\n\n" +
                      $"[bold]Summary:[/]\n{Markup.Escape(summary)}"))
            .Header($"[bold {statusColor}]Session Result[/]")
            .Border(BoxBorder.Double)
            .BorderStyle(new Style(success ? Color.Green : Color.Red));

        AnsiConsole.Write(summaryPanel);
        AnsiConsole.WriteLine();

        // 액션 히스토리 (상세)
        if (_actions.Count > 0)
        {
            PrintActionHistory();
        }
    }

    /// <summary>
    /// 액션 히스토리 출력
    /// </summary>
    private void PrintActionHistory()
    {
        AnsiConsole.Write(new Rule("[dim]Action History[/]").RuleStyle("dim"));

        var table = new Table()
            .Border(TableBorder.Simple)
            .AddColumn(new TableColumn("[bold]#[/]").Centered())
            .AddColumn(new TableColumn("[bold]Action[/]"))
            .AddColumn(new TableColumn("[bold]Plugin[/]"))
            .AddColumn(new TableColumn("[bold]Status[/]").Centered())
            .AddColumn(new TableColumn("[bold]Duration[/]").RightAligned());

        foreach (var action in _actions)
        {
            var statusStr = action.Status switch
            {
                ActionStatus.Success => "[green]✓[/]",
                ActionStatus.Failed => "[red]✗[/]",
                ActionStatus.Running => "[yellow]...[/]",
                _ => "[dim]?[/]"
            };

            var duration = action.EndTime.HasValue
                ? $"{(action.EndTime.Value - action.StartTime).TotalMilliseconds:F0}ms"
                : "-";

            table.AddRow(
                $"[dim]{action.StepNumber}[/]",
                Markup.Escape(TruncateResult(action.ActionName, 30)),
                $"[cyan]{action.Plugin}[/]",
                statusStr,
                $"[dim]{duration}[/]"
            );
        }

        AnsiConsole.Write(table);
    }

    /// <summary>
    /// 에러 표시
    /// </summary>
    public void PrintError(string message, Exception? ex = null)
    {
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine($"[red][[ERROR]][/] {Markup.Escape(message)}");

        if (ex != null)
        {
            AnsiConsole.WriteException(ex, ExceptionFormats.ShortenPaths);
        }
    }

    /// <summary>
    /// 정보 메시지
    /// </summary>
    public void PrintInfo(string message)
    {
        AnsiConsole.MarkupLine($"[blue][[INFO]][/] {Markup.Escape(message)}");
    }

    /// <summary>
    /// 경고 메시지
    /// </summary>
    public void PrintWarning(string message)
    {
        AnsiConsole.MarkupLine($"[yellow][[WARN]][/] {Markup.Escape(message)}");
    }

    /// <summary>
    /// 성공 메시지
    /// </summary>
    public void PrintSuccess(string message)
    {
        AnsiConsole.MarkupLine($"[green][[OK]][/] {Markup.Escape(message)}");
    }

    /// <summary>
    /// LLM 응답 출력 (마크다운 스타일)
    /// </summary>
    public void PrintLlmResponse(string response)
    {
        AnsiConsole.WriteLine();

        var panel = new Panel(new Markup(FormatMarkdown(response)))
            .Border(BoxBorder.Rounded)
            .BorderStyle(new Style(Color.Blue))
            .Padding(1, 0);

        AnsiConsole.Write(panel);
    }

    /// <summary>
    /// 코드 블록 출력
    /// </summary>
    public void PrintCode(string code, string language = "")
    {
        AnsiConsole.WriteLine();

        var panel = new Panel(new Text(code))
            .Header($"[bold cyan]{(string.IsNullOrEmpty(language) ? "Code" : language)}[/]")
            .Border(BoxBorder.Rounded)
            .BorderStyle(new Style(Color.Cyan1));

        AnsiConsole.Write(panel);
    }

    private static string TruncateResult(string text, int maxLength = 100)
    {
        if (string.IsNullOrEmpty(text)) return "";
        text = text.Replace("\n", " ").Replace("\r", "");
        return text.Length <= maxLength ? text : text[..(maxLength - 3)] + "...";
    }

    private static string FormatValue(object value)
    {
        return value switch
        {
            string s => $"\"{TruncateResult(s, 30)}\"",
            bool b => b.ToString(CultureInfo.InvariantCulture).ToLowerInvariant(),
            null => "null",
            _ => value.ToString() ?? ""
        };
    }

    private static string FormatMarkdown(string text)
    {
        // 간단한 마크다운 -> Spectre.Console 마크업 변환
        return text
            .Replace("**", "[bold]", StringComparison.Ordinal)
            .Replace("__", "[/]", StringComparison.Ordinal)
            .Replace("`", "[cyan]", StringComparison.Ordinal);
    }

    public void Dispose()
    {
        // 정리 작업
    }
}

/// <summary>
/// Agent 액션 상태
/// </summary>
public enum ActionStatus
{
    Running,
    Success,
    Failed
}

/// <summary>
/// Agent 액션 정보
/// </summary>
public class AgentAction
{
    public int StepNumber { get; set; }
    public string ActionName { get; set; } = "";
    public string Plugin { get; set; } = "";
    public string Description { get; set; } = "";
    public DateTime StartTime { get; set; }
    public DateTime? EndTime { get; set; }
    public ActionStatus Status { get; set; }
    public string? Result { get; set; }
    public string? Error { get; set; }
}
