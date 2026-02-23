using System.Text.RegularExpressions;
using LaboMax.CLI.Models;

namespace LaboMax.CLI.Analyzers;

/// <summary>
/// Phase 5: Testing & Reliability (테스트 및 신뢰성)
/// - 테스트 커버리지
/// - 테스트 품질
/// - 에러 복구
/// - 관찰 가능성
/// </summary>
public sealed class Phase05_TestingAnalyzer : PhaseAnalyzerBase
{
    public override int PhaseNumber => 5;
    public override string PhaseName => "Testing & Reliability";
    public override string Description => "테스트 커버리지, 품질, 신뢰성 분석";

    protected override async Task AnalyzeCoreAsync(
        AnalysisContext context,
        List<Issue> issues,
        List<string> strengths,
        CancellationToken ct)
    {
        await Task.Run(() =>
        {
            AnalyzeTestCoverage(context, issues, strengths);
            AnalyzeTestQuality(context, issues, strengths);
            AnalyzeErrorRecovery(context, issues, strengths);
            AnalyzeObservability(context, issues, strengths);
        }, ct);
    }

    private void AnalyzeTestCoverage(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var testFiles = context.TestFiles;
        var sourceFiles = context.SourceFiles.Where(f => f.Extension == ".cs" && !f.Path.Contains("Test")).ToList();

        if (testFiles.Count == 0)
        {
            issues.Add(CreateIssue(
                "테스트 파일 없음",
                "프로젝트에 테스트 파일이 없습니다. 테스트는 필수입니다.",
                IssueSeverity.Critical,
                IssueCategory.Testing,
                suggestedFix: "xUnit, NUnit, 또는 MSTest로 단위 테스트를 추가하세요."
            ));
            return;
        }

        // 테스트 비율 계산 (간단한 추정)
        var testRatio = (double)testFiles.Count / Math.Max(1, sourceFiles.Count);

        if (testRatio >= 0.8)
        {
            strengths.Add($"높은 테스트 파일 비율 ({testRatio:P0})");
        }
        else if (testRatio >= 0.5)
        {
            strengths.Add($"적절한 테스트 파일 비율 ({testRatio:P0})");
        }
        else
        {
            issues.Add(CreateIssue(
                "낮은 테스트 커버리지",
                $"테스트 파일 비율이 {testRatio:P0}입니다. 80% 이상을 권장합니다.",
                IssueSeverity.Major,
                IssueCategory.Testing,
                suggestedFix: "핵심 비즈니스 로직에 대한 테스트를 추가하세요."
            ));
        }

        // 테스트 프레임워크 확인
        var deps = context.Metadata.Dependencies;
        var hasXUnit = deps.Any(d => d.Name.Contains("xunit", StringComparison.OrdinalIgnoreCase));
        var hasNUnit = deps.Any(d => d.Name.Contains("nunit", StringComparison.OrdinalIgnoreCase));
        var hasMSTest = deps.Any(d => d.Name.Contains("MSTest", StringComparison.OrdinalIgnoreCase));

        if (hasXUnit || hasNUnit || hasMSTest)
        {
            var framework = hasXUnit ? "xUnit" : hasNUnit ? "NUnit" : "MSTest";
            strengths.Add($"{framework} 테스트 프레임워크 사용");
        }

        // Moq 등 목킹 라이브러리 확인
        var hasMocking = deps.Any(d =>
            d.Name.Contains("Moq", StringComparison.OrdinalIgnoreCase) ||
            d.Name.Contains("NSubstitute", StringComparison.OrdinalIgnoreCase) ||
            d.Name.Contains("FakeItEasy", StringComparison.OrdinalIgnoreCase));

        if (hasMocking)
        {
            strengths.Add("목킹 라이브러리 사용");
        }
    }

    private void AnalyzeTestQuality(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var goodNamingCount = 0;
        var poorNamingCount = 0;
        var assertionCount = 0;

        foreach (var testFile in context.TestFiles)
        {
            if (!File.Exists(testFile)) continue;

            var content = File.ReadAllText(testFile);

            // 좋은 테스트 네이밍 확인 (Should...When... 패턴)
            var goodNameMatches = Regex.Matches(content, @"public\s+(async\s+)?void\s+\w+_(Should|When|Given|Returns|Throws)\w+");
            goodNamingCount += goodNameMatches.Count;

            // 나쁜 테스트 네이밍 확인 (Test1, TestMethod 등)
            var poorNameMatches = Regex.Matches(content, @"public\s+(async\s+)?void\s+Test\d+|TestMethod\d*");
            poorNamingCount += poorNameMatches.Count;

            // Assert 사용 확인
            assertionCount += Regex.Matches(content, @"\bAssert\.|\.Should\(|\.ShouldBe|\.Verify\(").Count;

            // 빈 테스트 탐지
            if (Regex.IsMatch(content, @"\[Fact\][^}]*\{\s*\}") ||
                Regex.IsMatch(content, @"\[Test\][^}]*\{\s*\}"))
            {
                issues.Add(CreateIssue(
                    "빈 테스트 메서드",
                    "구현되지 않은 빈 테스트가 있습니다.",
                    IssueSeverity.Minor,
                    IssueCategory.Testing,
                    filePath: testFile,
                    suggestedFix: "테스트를 구현하거나 제거하세요.",
                    isQuickWin: true
                ));
            }

            // Thread.Sleep 사용 탐지 (Flaky 테스트 원인)
            if (content.Contains("Thread.Sleep") || content.Contains("Task.Delay"))
            {
                issues.Add(CreateIssue(
                    "테스트에서 Sleep 사용",
                    "Thread.Sleep이나 Task.Delay는 Flaky 테스트의 원인이 됩니다.",
                    IssueSeverity.Minor,
                    IssueCategory.Testing,
                    filePath: testFile,
                    suggestedFix: "Fake Timer나 이벤트 기반 동기화를 사용하세요."
                ));
            }
        }

        if (goodNamingCount > poorNamingCount)
        {
            strengths.Add("좋은 테스트 네이밍 컨벤션");
        }
        else if (poorNamingCount > 0)
        {
            issues.Add(CreateIssue(
                "테스트 네이밍 개선 필요",
                "Test1, TestMethod 같은 의미 없는 테스트 이름이 있습니다.",
                IssueSeverity.Minor,
                IssueCategory.Testing,
                suggestedFix: "Should...When... 또는 Given...When...Then 패턴을 사용하세요.",
                isQuickWin: true
            ));
        }

        if (assertionCount == 0 && context.TestFiles.Count > 0)
        {
            issues.Add(CreateIssue(
                "Assert 없는 테스트",
                "테스트에 Assert가 없으면 아무것도 검증하지 않습니다.",
                IssueSeverity.Major,
                IssueCategory.Testing,
                suggestedFix: "각 테스트에 의미 있는 Assert를 추가하세요."
            ));
        }
    }

    private void AnalyzeErrorRecovery(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var hasCircuitBreaker = false;
        var hasRetry = false;
        var hasHealthCheck = false;

        foreach (var file in context.SourceFiles.Where(f => f.Extension == ".cs"))
        {
            var content = file.Content;

            // Circuit Breaker 패턴 확인
            if (content.Contains("CircuitBreaker") || content.Contains("Polly") ||
                content.Contains("BrokenCircuit"))
            {
                hasCircuitBreaker = true;
            }

            // Retry 패턴 확인
            if (content.Contains("Retry") || content.Contains("WaitAndRetry"))
            {
                hasRetry = true;
            }

            // Health Check 확인
            if (content.Contains("AddHealthChecks") || content.Contains("IHealthCheck"))
            {
                hasHealthCheck = true;
            }
        }

        // Polly 패키지 확인
        var deps = context.Metadata.Dependencies;
        if (deps.Any(d => d.Name.Contains("Polly")))
        {
            hasCircuitBreaker = true;
            hasRetry = true;
            strengths.Add("Polly로 복원력 패턴 구현");
        }

        if (hasCircuitBreaker)
        {
            strengths.Add("Circuit Breaker 패턴 구현");
        }
        else if (context.Metadata.ProjectType == ProjectType.DotNetWeb)
        {
            issues.Add(CreateIssue(
                "Circuit Breaker 없음",
                "외부 서비스 호출에 Circuit Breaker가 없으면 연쇄 실패가 발생할 수 있습니다.",
                IssueSeverity.Minor,
                IssueCategory.Testing,
                suggestedFix: "Polly로 Circuit Breaker를 추가하세요."
            ));
        }

        if (hasRetry)
        {
            strengths.Add("재시도 로직 구현");
        }

        if (hasHealthCheck)
        {
            strengths.Add("Health Check 엔드포인트 구현");
        }
        else if (context.Metadata.ProjectType == ProjectType.DotNetWeb)
        {
            issues.Add(CreateIssue(
                "Health Check 없음",
                "Health Check가 없으면 서비스 상태를 모니터링할 수 없습니다.",
                IssueSeverity.Minor,
                IssueCategory.Testing,
                suggestedFix: "AddHealthChecks()로 Health Check를 추가하세요.",
                isQuickWin: true
            ));
        }
    }

    private void AnalyzeObservability(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var hasLogging = false;
        var hasMetrics = false;
        var hasTracing = false;

        foreach (var file in context.SourceFiles.Where(f => f.Extension == ".cs"))
        {
            var content = file.Content;

            // 로깅 확인
            if (content.Contains("ILogger<") || content.Contains("_logger.Log") ||
                content.Contains("Serilog") || content.Contains("NLog"))
            {
                hasLogging = true;
            }

            // 메트릭 확인
            if (content.Contains("Meter") || content.Contains("Counter<") ||
                content.Contains("Prometheus") || content.Contains("AddMetrics"))
            {
                hasMetrics = true;
            }

            // 분산 트레이싱 확인
            if (content.Contains("OpenTelemetry") || content.Contains("ActivitySource") ||
                content.Contains("Jaeger") || content.Contains("Zipkin"))
            {
                hasTracing = true;
            }
        }

        var deps = context.Metadata.Dependencies;

        // Serilog 확인
        if (deps.Any(d => d.Name.Contains("Serilog")))
        {
            hasLogging = true;
            strengths.Add("Serilog 구조화된 로깅");
        }

        // OpenTelemetry 확인
        if (deps.Any(d => d.Name.Contains("OpenTelemetry")))
        {
            hasTracing = true;
            strengths.Add("OpenTelemetry 분산 트레이싱");
        }

        if (hasLogging)
        {
            strengths.Add("로깅 구현됨");
        }
        else
        {
            issues.Add(CreateIssue(
                "로깅 미구현",
                "로깅이 없으면 프로덕션 문제 진단이 불가능합니다.",
                IssueSeverity.Major,
                IssueCategory.Testing,
                suggestedFix: "Serilog 또는 Microsoft.Extensions.Logging을 추가하세요."
            ));
        }

        if (hasMetrics)
        {
            strengths.Add("메트릭 수집 구현됨");
        }

        if (hasTracing)
        {
            strengths.Add("분산 트레이싱 구현됨");
        }
    }
}
