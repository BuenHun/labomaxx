using System.Text.Json;
using LaboMax.CLI.Models;
using LaboMax.CLI.Output;
using LaboMax.CLI.Services;
using Spectre.Console;
using Spectre.Console.Cli;
using System.ComponentModel;

namespace LaboMax.CLI.Commands;

/// <summary>
/// 코드 리뷰 명령어
/// </summary>
public sealed class ReviewCommand : AsyncCommand<ReviewCommand.Settings>
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };
    public sealed class Settings : CommandSettings
    {
        [CommandArgument(0, "[path]")]
        [Description("분석할 프로젝트 경로 (기본: 현재 디렉토리)")]
        public string? Path { get; init; }

        [CommandOption("--full")]
        [Description("12단계 전체 분석")]
        public bool Full { get; init; } = true;

        [CommandOption("--quick")]
        [Description("핵심 4단계 빠른 분석")]
        public bool Quick { get; init; }

        [CommandOption("--security")]
        [Description("보안 집중 분석")]
        public bool Security { get; init; }

        [CommandOption("--performance")]
        [Description("성능 집중 분석")]
        public bool Performance { get; init; }

        [CommandOption("-o|--output <format>")]
        [Description("출력 형식 (console, markdown, json, word)")]
        [DefaultValue("console")]
        public string Output { get; init; } = "console";

        [CommandOption("--out <file>")]
        [Description("출력 파일 경로")]
        public string? OutFile { get; init; }

        [CommandOption("-v|--verbose")]
        [Description("상세 출력")]
        public bool Verbose { get; init; }
    }

    public override async Task<int> ExecuteAsync(CommandContext context, Settings settings)
    {
        try
        {
            var projectPath = settings.Path ?? Directory.GetCurrentDirectory();

            // 분석 모드 결정
            var mode = AnalysisMode.Full;
            if (settings.Quick) mode = AnalysisMode.Quick;
            else if (settings.Security) mode = AnalysisMode.Security;
            else if (settings.Performance) mode = AnalysisMode.Performance;

            // 분석 옵션
            var options = new AnalysisOptions
            {
                Mode = mode,
                EnableLlm = false, // LLM은 선택적
                Verbose = settings.Verbose,
                OutputFormat = settings.Output.ToUpperInvariant() switch
                {
                    "MARKDOWN" or "MD" => OutputFormat.Markdown,
                    "JSON" => OutputFormat.Json,
                    "WORD" or "DOCX" => OutputFormat.Word,
                    _ => OutputFormat.Console
                },
                OutputPath = settings.OutFile
            };

            ConsoleOutput.PrintInfo($"프로젝트 분석 시작: {projectPath}");
            ConsoleOutput.PrintInfo($"분석 모드: {mode}");

            // 분석 서비스 생성 및 실행
            var service = new ProjectAnalysisService();

            var result = await AnsiConsole.Status()
                .Spinner(Spinner.Known.Dots)
                .SpinnerStyle(Style.Parse("blue"))
                .StartAsync("분석 중...", async ctx =>
                {
                    return await service.AnalyzeAsync(
                        projectPath,
                        options,
                        new Progress<string>(msg => ctx.Status(msg)),
                        CancellationToken.None);
                });

            // 결과 출력
            switch (options.OutputFormat)
            {
                case OutputFormat.Console:
                    ConsoleOutput.PrintAnalysisResult(result);
                    break;

                case OutputFormat.Markdown:
                    var markdown = MarkdownOutput.GenerateReport(result);
                    if (settings.OutFile != null)
                    {
                        await File.WriteAllTextAsync(settings.OutFile, markdown);
                        ConsoleOutput.PrintSuccess($"Markdown 리포트 저장됨: {settings.OutFile}");
                    }
                    else
                    {
                        Console.WriteLine(markdown);
                    }
                    break;

                case OutputFormat.Json:
                    var json = JsonSerializer.Serialize(result, JsonOptions);
                    if (settings.OutFile != null)
                    {
                        await File.WriteAllTextAsync(settings.OutFile, json);
                        ConsoleOutput.PrintSuccess($"JSON 리포트 저장됨: {settings.OutFile}");
                    }
                    else
                    {
                        Console.WriteLine(json);
                    }
                    break;

                case OutputFormat.Word:
                    var outPath = settings.OutFile ?? $"review-report-{DateTime.Now:yyyyMMdd-HHmmss}.docx";
                    WordDocumentGenerator.GenerateReport(result, outPath);
                    ConsoleOutput.PrintSuccess($"Word 리포트 저장됨: {outPath}");
                    break;
            }

            // 결과에 따른 종료 코드
            return result.ProductionReadiness == ProductionReadiness.Ready ? 0 :
                   result.ProductionReadiness == ProductionReadiness.NeedsWork ? 1 : 2;
        }
        catch (Exception ex)
        {
            ConsoleOutput.PrintError("분석 중 오류 발생", ex);
            return -1;
        }
    }
}

/// <summary>
/// QA Fortress 명령어
/// </summary>
public sealed class QaCommand : AsyncCommand<QaCommand.Settings>
{
    public sealed class Settings : CommandSettings
    {
        [CommandArgument(0, "[path]")]
        [Description("분석할 프로젝트 경로")]
        public string? Path { get; init; }

        [CommandOption("--full")]
        [Description("12단계 전체 QA")]
        public bool Full { get; init; } = true;

        [CommandOption("--gen-tests")]
        [Description("테스트 코드 생성")]
        public bool GenTests { get; init; }

        [CommandOption("--fix-all")]
        [Description("발견된 이슈 자동 수정")]
        public bool FixAll { get; init; }
    }

    public override async Task<int> ExecuteAsync(CommandContext context, Settings settings)
    {
        var projectPath = settings.Path ?? Directory.GetCurrentDirectory();

        ConsoleOutput.PrintInfo("QA Fortress 시작...");
        ConsoleOutput.PrintInfo($"프로젝트: {projectPath}");

        // QA 분석 수행
        var service = new ProjectAnalysisService();
        var options = new AnalysisOptions
        {
            Mode = AnalysisMode.Full,
            GenerateFixes = settings.FixAll,
            GenerateTests = settings.GenTests
        };

        var result = await service.AnalyzeAsync(projectPath, options);

        ConsoleOutput.PrintAnalysisResult(result);

        if (result.CriticalCount > 0)
        {
            ConsoleOutput.PrintWarning($"{result.CriticalCount}개의 Critical 이슈가 있습니다.");
            ConsoleOutput.PrintInfo("labomax review --fix 로 자동 수정을 시도하세요.");
        }

        return result.CriticalCount == 0 ? 0 : 1;
    }
}

/// <summary>
/// 전체 감사 명령어
/// </summary>
public sealed class AuditCommand : AsyncCommand<AuditCommand.Settings>
{
    public sealed class Settings : CommandSettings
    {
        [CommandArgument(0, "[path]")]
        [Description("분석할 프로젝트 경로")]
        public string? Path { get; init; }

        [CommandOption("--fix")]
        [Description("자동 수정 적용")]
        public bool Fix { get; init; }

        [CommandOption("-o|--output <format>")]
        [Description("출력 형식")]
        [DefaultValue("console")]
        public string Output { get; init; } = "console";
    }

    public override async Task<int> ExecuteAsync(CommandContext context, Settings settings)
    {
        var projectPath = settings.Path ?? Directory.GetCurrentDirectory();

        ConsoleOutput.PrintInfo("전체 감사 시작...");

        var service = new ProjectAnalysisService();
        var options = new AnalysisOptions
        {
            Mode = AnalysisMode.Full,
            GenerateFixes = settings.Fix
        };

        var result = await service.AnalyzeAsync(projectPath, options);

        ConsoleOutput.PrintAnalysisResult(result);

        // Word 리포트 자동 생성
        var reportPath = $"audit-report-{DateTime.Now:yyyyMMdd-HHmmss}.docx";
        WordDocumentGenerator.GenerateReport(result, reportPath);
        ConsoleOutput.PrintSuccess($"감사 리포트 저장됨: {reportPath}");

        return result.ProductionReadiness == ProductionReadiness.Ready ? 0 : 1;
    }
}

/// <summary>
/// 사용법 문서 생성 명령어
/// </summary>
public sealed class DocsCommand : Command<DocsCommand.Settings>
{
    public sealed class Settings : CommandSettings
    {
        [CommandOption("-o|--output <file>")]
        [Description("출력 파일 경로")]
        public string Output { get; init; } = "LaboMax-CLI-사용가이드.docx";
    }

    public override int Execute(CommandContext context, Settings settings)
    {
        ConsoleOutput.PrintInfo("사용법 문서 생성 중...");

        WordDocumentGenerator.GenerateUsageGuide(settings.Output);

        ConsoleOutput.PrintSuccess($"사용법 문서 저장됨: {settings.Output}");
        return 0;
    }
}
