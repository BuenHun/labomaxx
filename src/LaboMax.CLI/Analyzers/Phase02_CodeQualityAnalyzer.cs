using System.Text.RegularExpressions;
using LaboMax.CLI.Models;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace LaboMax.CLI.Analyzers;

/// <summary>
/// Phase 2: Code Quality Deep Dive (코드 품질 분석)
/// - SOLID 원칙 준수
/// - DRY/KISS/YAGNI 균형
/// - 에러 처리 전략
/// - 타입 안정성
/// - 코드 스멜 탐지
/// - 디자인 패턴 사용
/// </summary>
public sealed class Phase02_CodeQualityAnalyzer : PhaseAnalyzerBase
{
    public override int PhaseNumber => 2;
    public override string PhaseName => "Code Quality";
    public override string Description => "SOLID 원칙, 코드 스멜, 에러 처리 분석";

    protected override async Task AnalyzeCoreAsync(
        AnalysisContext context,
        List<Issue> issues,
        List<string> strengths,
        CancellationToken ct)
    {
        await Task.Run(() =>
        {
            AnalyzeCodeSmells(context, issues, strengths);
            AnalyzeErrorHandling(context, issues, strengths);
            AnalyzeNamingConventions(context, issues, strengths);
            AnalyzeTypeSafety(context, issues, strengths);
            AnalyzeMagicNumbers(context, issues, strengths);
            AnalyzeSolidPrinciples(context, issues, strengths);
        }, ct);
    }

    private void AnalyzeCodeSmells(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var longMethods = 0;
        var deepNesting = 0;
        var largeClasses = 0;

        foreach (var file in context.SourceFiles.Where(f => f.Extension == ".cs"))
        {
            var lines = file.Content.Split('\n');

            // 긴 메서드 탐지 (30줄 이상)
            var methodLines = 0;
            var braceDepth = 0;
            var inMethod = false;
            var maxNesting = 0;

            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i].Trim();

                // 메서드 시작 감지 (간단한 휴리스틱)
                if (Regex.IsMatch(line, @"^\s*(public|private|protected|internal|async).*\(.*\)\s*$"))
                {
                    inMethod = true;
                    methodLines = 0;
                    braceDepth = 0;
                }

                if (inMethod)
                {
                    methodLines++;
                    braceDepth += line.Count(c => c == '{') - line.Count(c => c == '}');
                    maxNesting = Math.Max(maxNesting, braceDepth);

                    if (braceDepth <= 0 && methodLines > 1)
                    {
                        if (methodLines > 30)
                        {
                            longMethods++;
                            if (longMethods <= 3) // 처음 3개만 보고
                            {
                                issues.Add(CreateIssue(
                                    "긴 메서드",
                                    $"메서드가 {methodLines}줄입니다. 30줄 이하로 분리하세요.",
                                    IssueSeverity.Minor,
                                    IssueCategory.CodeQuality,
                                    filePath: file.RelativePath,
                                    lineNumber: i - methodLines + 1,
                                    suggestedFix: "메서드를 작은 단위로 분리하세요. Extract Method 리팩토링을 적용하세요."
                                ));
                            }
                        }
                        inMethod = false;
                    }
                }
            }

            // 깊은 중첩 탐지 (3레벨 이상)
            if (maxNesting > 3)
            {
                deepNesting++;
                if (deepNesting <= 3)
                {
                    issues.Add(CreateIssue(
                        "깊은 중첩",
                        $"최대 중첩 깊이가 {maxNesting}입니다. 3레벨 이하를 유지하세요.",
                        IssueSeverity.Minor,
                        IssueCategory.CodeQuality,
                        filePath: file.RelativePath,
                        suggestedFix: "Early return 패턴이나 Guard Clause를 사용하세요."
                    ));
                }
            }

            // 큰 파일 탐지 (500줄 이상)
            if (file.LineCount > 500)
            {
                largeClasses++;
                issues.Add(CreateIssue(
                    "큰 파일",
                    $"파일이 {file.LineCount}줄입니다. 단일 책임 원칙을 위반할 수 있습니다.",
                    IssueSeverity.Minor,
                    IssueCategory.CodeQuality,
                    filePath: file.RelativePath,
                    suggestedFix: "클래스를 더 작은 단위로 분리하세요."
                ));
            }
        }

        if (longMethods == 0 && deepNesting == 0 && largeClasses == 0)
        {
            strengths.Add("코드 스멜 없음 - 깔끔한 코드 구조");
        }

        if (longMethods > 3)
        {
            issues.Add(CreateIssue(
                "다수의 긴 메서드",
                $"30줄 이상의 메서드가 {longMethods}개 있습니다.",
                IssueSeverity.Major,
                IssueCategory.CodeQuality,
                suggestedFix: "전체적인 리팩토링이 필요합니다."
            ));
        }
    }

    private void AnalyzeErrorHandling(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var emptyCatchCount = 0;
        var genericCatchCount = 0;
        var properErrorHandling = 0;

        foreach (var file in context.SourceFiles.Where(f => f.Extension == ".cs"))
        {
            var content = file.Content;

            // 빈 catch 블록 탐지
            var emptyCatchMatches = Regex.Matches(content, @"catch\s*\([^)]*\)\s*\{\s*\}");
            if (emptyCatchMatches.Count > 0)
            {
                emptyCatchCount += emptyCatchMatches.Count;
                issues.Add(CreateIssue(
                    "빈 catch 블록",
                    "예외를 삼키면 디버깅이 불가능합니다. 최소한 로깅하세요.",
                    IssueSeverity.Critical,
                    IssueCategory.CodeQuality,
                    filePath: file.RelativePath,
                    suggestedFix: "catch 블록에서 예외를 로깅하거나 적절히 처리하세요.",
                    fixCode: @"catch (Exception ex)
{
    _logger.LogError(ex, ""Operation failed"");
    throw; // 또는 적절한 처리
}"
                ));
            }

            // 일반 Exception catch 탐지
            var genericCatchMatches = Regex.Matches(content, @"catch\s*\(\s*Exception\s+\w+\s*\)");
            if (genericCatchMatches.Count > 0)
            {
                genericCatchCount += genericCatchMatches.Count;
            }

            // Result<T> 패턴 사용 확인
            if (content.Contains("Result<") || content.Contains("Result.Success") || content.Contains("Result.Failure"))
            {
                properErrorHandling++;
            }

            // throw new Exception 탐지 (구체적 예외 사용 권장)
            if (Regex.IsMatch(content, @"throw\s+new\s+Exception\s*\("))
            {
                issues.Add(CreateIssue(
                    "일반 Exception throw",
                    "구체적인 예외 타입을 사용하세요 (ArgumentException, InvalidOperationException 등).",
                    IssueSeverity.Minor,
                    IssueCategory.CodeQuality,
                    filePath: file.RelativePath,
                    suggestedFix: "도메인별 커스텀 예외 클래스를 만들거나 더 구체적인 예외를 사용하세요."
                ));
            }
        }

        if (emptyCatchCount == 0)
        {
            strengths.Add("빈 catch 블록 없음 - 적절한 예외 처리");
        }

        if (properErrorHandling > 0)
        {
            strengths.Add("Result<T> 패턴 사용 - 명시적 에러 처리");
        }

        if (genericCatchCount > 5)
        {
            issues.Add(CreateIssue(
                "과도한 일반 Exception catch",
                $"catch(Exception)이 {genericCatchCount}번 사용되었습니다. 구체적인 예외를 catch하세요.",
                IssueSeverity.Minor,
                IssueCategory.CodeQuality,
                suggestedFix: "각 상황에 맞는 구체적인 예외 타입을 catch하세요."
            ));
        }
    }

    private void AnalyzeNamingConventions(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var namingIssues = 0;

        foreach (var file in context.SourceFiles.Where(f => f.Extension == ".cs"))
        {
            var content = file.Content;

            // 헝가리안 표기법 탐지
            if (Regex.IsMatch(content, @"\b(str|int|bool|obj|arr|lst|dict)[A-Z]\w*"))
            {
                namingIssues++;
                if (namingIssues <= 2)
                {
                    issues.Add(CreateIssue(
                        "헝가리안 표기법 사용",
                        "strName, intCount 같은 헝가리안 표기법은 현대 C#에서 권장되지 않습니다.",
                        IssueSeverity.Minor,
                        IssueCategory.CodeQuality,
                        filePath: file.RelativePath,
                        suggestedFix: "타입 정보 없이 의미 있는 이름을 사용하세요: name, count",
                        isQuickWin: true
                    ));
                }
            }

            // 짧은 변수명 탐지 (단, i, j, k 등 루프 변수 제외)
            var shortVarMatches = Regex.Matches(content, @"\b(var|int|string|bool)\s+([a-z])\s*=");
            foreach (Match match in shortVarMatches)
            {
                var varName = match.Groups[2].Value;
                if (!AllowedShortVarNames.Contains(varName))
                {
                    namingIssues++;
                    break;
                }
            }

            // 대문자 상수 확인
            if (Regex.IsMatch(content, @"const\s+\w+\s+[A-Z][A-Z_0-9]+\s*="))
            {
                // 좋은 패턴
            }
        }

        if (namingIssues == 0)
        {
            strengths.Add("일관된 네이밍 컨벤션");
        }
    }

    private static readonly string[] AllowedShortVarNames = ["i", "j", "k", "x", "y", "z", "n"];

    private void AnalyzeTypeSafety(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var dynamicUsageCount = 0;
        var nullableEnabled = false;

        foreach (var file in context.SourceFiles.Where(f => f.Extension == ".cs"))
        {
            var content = file.Content;

            // dynamic 사용 탐지
            var dynamicMatches = Regex.Matches(content, @"\bdynamic\s+\w+");
            dynamicUsageCount += dynamicMatches.Count;

            // object 타입 과다 사용 탐지
            var objectMatches = Regex.Matches(content, @"\bobject\s+\w+\s*[=;]");
            if (objectMatches.Count > 3)
            {
                issues.Add(CreateIssue(
                    "object 타입 과다 사용",
                    "object 타입은 타입 안전성을 저하시킵니다. 제네릭이나 구체 타입을 사용하세요.",
                    IssueSeverity.Minor,
                    IssueCategory.CodeQuality,
                    filePath: file.RelativePath,
                    suggestedFix: "제네릭 <T>나 구체적인 타입을 사용하세요."
                ));
            }

            // #nullable enable 확인
            if (content.Contains("#nullable enable") || content.Contains("<Nullable>enable</Nullable>"))
            {
                nullableEnabled = true;
            }
        }

        if (nullableEnabled)
        {
            strengths.Add("Nullable Reference Types 활성화");
        }
        else
        {
            var hasCsFiles = context.SourceFiles.Any(f => f.Extension == ".cs");
            if (hasCsFiles)
            {
                issues.Add(CreateIssue(
                    "Nullable Reference Types 비활성화",
                    "C# nullable 기능이 활성화되지 않았습니다. NullReferenceException 방지에 도움이 됩니다.",
                    IssueSeverity.Minor,
                    IssueCategory.CodeQuality,
                    suggestedFix: ".csproj에 <Nullable>enable</Nullable>를 추가하세요.",
                    isQuickWin: true
                ));
            }
        }

        if (dynamicUsageCount > 5)
        {
            issues.Add(CreateIssue(
                "dynamic 타입 과다 사용",
                $"dynamic이 {dynamicUsageCount}번 사용되었습니다. 타입 안전성이 저하됩니다.",
                IssueSeverity.Major,
                IssueCategory.CodeQuality,
                suggestedFix: "가능하면 정적 타입으로 변환하세요."
            ));
        }
    }

    private void AnalyzeMagicNumbers(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var magicNumberCount = 0;

        foreach (var file in context.SourceFiles.Where(f => f.Extension == ".cs"))
        {
            var content = file.Content;

            // 매직 넘버 탐지 (0, 1, -1, 2 제외)
            var numberMatches = Regex.Matches(content, @"(?<!const\s+\w+\s+=\s*)(?<!\w)([3-9]|[1-9]\d{1,})\b(?!\s*[;,\]])");

            foreach (Match match in numberMatches)
            {
                // 상수 정의나 리터럴 배열이 아닌 경우만
                var startIdx = Math.Max(0, match.Index - 50);
                var length = Math.Min(100, content.Length - startIdx);
                if (!Regex.IsMatch(content.AsSpan(startIdx, length), @"(const|readonly|static\s+readonly|new\s+\w+\s*\[|\{)"))
                {
                    magicNumberCount++;
                    break; // 파일당 하나만
                }
            }
        }

        if (magicNumberCount > 5)
        {
            issues.Add(CreateIssue(
                "매직 넘버 사용",
                "의미를 알 수 없는 숫자가 코드에 직접 사용되고 있습니다.",
                IssueSeverity.Minor,
                IssueCategory.CodeQuality,
                suggestedFix: "명명된 상수로 추출하세요. 예: const int MaxRetryCount = 3;",
                isQuickWin: true
            ));
        }
        else if (magicNumberCount == 0)
        {
            strengths.Add("매직 넘버 없이 명명된 상수 사용");
        }
    }

    private void AnalyzeSolidPrinciples(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        // 인터페이스 사용 확인 (DIP)
        var hasInterfaces = context.SourceFiles
            .Where(f => f.Extension == ".cs")
            .Any(f => f.Content.Contains("interface I"));

        if (hasInterfaces)
        {
            strengths.Add("인터페이스를 통한 의존성 역전 (DIP)");
        }

        // 생성자 주입 확인
        var hasConstructorInjection = context.SourceFiles
            .Where(f => f.Extension == ".cs")
            .Any(f => Regex.IsMatch(f.Content, @"public\s+\w+\s*\(\s*I\w+\s+_?\w+"));

        if (hasConstructorInjection)
        {
            strengths.Add("생성자 주입을 통한 의존성 주입");
        }

        // 거대 인터페이스 탐지 (ISP 위반)
        foreach (var file in context.SourceFiles.Where(f => f.Extension == ".cs"))
        {
            var content = file.Content;
            var interfaceMatches = Regex.Matches(content, @"interface\s+I\w+\s*\{([^}]+)\}");

            foreach (Match match in interfaceMatches)
            {
                var body = match.Groups[1].Value;
                var methodCount = Regex.Matches(body, @"\w+\s+\w+\s*\(").Count;

                if (methodCount > 10)
                {
                    issues.Add(CreateIssue(
                        "거대 인터페이스 (ISP 위반)",
                        $"인터페이스에 {methodCount}개의 메서드가 있습니다. 더 작은 인터페이스로 분리하세요.",
                        IssueSeverity.Minor,
                        IssueCategory.CodeQuality,
                        filePath: file.RelativePath,
                        suggestedFix: "역할별로 인터페이스를 분리하세요."
                    ));
                }
            }
        }

        // 정적 메서드 과다 사용 확인 (테스트 어려움)
        var staticMethodCount = 0;
        foreach (var file in context.SourceFiles.Where(f => f.Extension == ".cs"))
        {
            staticMethodCount += Regex.Matches(file.Content, @"public\s+static\s+\w+\s+\w+\s*\(").Count;
        }

        if (staticMethodCount > 20)
        {
            issues.Add(CreateIssue(
                "정적 메서드 과다 사용",
                $"public static 메서드가 {staticMethodCount}개입니다. 테스트하기 어렵고 결합도가 높아집니다.",
                IssueSeverity.Minor,
                IssueCategory.CodeQuality,
                suggestedFix: "인스턴스 메서드로 변환하고 인터페이스를 통해 추상화하세요."
            ));
        }
    }
}
