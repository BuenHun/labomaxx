using System.Text.RegularExpressions;
using LaboMax.CLI.Models;

namespace LaboMax.CLI.Analyzers;

/// <summary>
/// Phase 3: Performance & Scalability (성능 및 확장성)
/// - 알고리즘 복잡도
/// - 데이터베이스 패턴
/// - 캐싱 전략
/// - 비동기/동시성
/// - 메모리 관리
/// </summary>
public sealed class Phase03_PerformanceAnalyzer : PhaseAnalyzerBase
{
    public override int PhaseNumber => 3;
    public override string PhaseName => "Performance & Scalability";
    public override string Description => "성능, 확장성, 알고리즘 복잡도 분석";

    protected override async Task AnalyzeCoreAsync(
        AnalysisContext context,
        List<Issue> issues,
        List<string> strengths,
        CancellationToken ct)
    {
        await Task.Run(() =>
        {
            AnalyzeAlgorithmComplexity(context, issues, strengths);
            AnalyzeDatabasePatterns(context, issues, strengths);
            AnalyzeAsyncUsage(context, issues, strengths);
            AnalyzeMemoryPatterns(context, issues, strengths);
            AnalyzeCachingStrategy(context, issues, strengths);
        }, ct);
    }

    private void AnalyzeAlgorithmComplexity(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var nestedLoopCount = 0;

        foreach (var file in context.SourceFiles.Where(f => f.Extension == ".cs"))
        {
            var content = file.Content;
            var lines = content.Split('\n');

            var loopDepth = 0;
            var maxLoopDepth = 0;

            foreach (var line in lines)
            {
                var trimmed = line.Trim();

                // 루프 시작 감지
                if (Regex.IsMatch(trimmed, @"\b(for|foreach|while)\s*\("))
                {
                    loopDepth++;
                    maxLoopDepth = Math.Max(maxLoopDepth, loopDepth);
                }

                // 루프 끝 감지 (간단한 휴리스틱)
                if (trimmed == "}" && loopDepth > 0)
                {
                    loopDepth--;
                }
            }

            if (maxLoopDepth >= 2)
            {
                nestedLoopCount++;
                if (maxLoopDepth >= 3)
                {
                    issues.Add(CreateIssue(
                        "O(n³) 이상 가능성",
                        $"3중 이상 중첩 루프가 감지되었습니다. 알고리즘 최적화가 필요할 수 있습니다.",
                        IssueSeverity.Major,
                        IssueCategory.Performance,
                        filePath: file.RelativePath,
                        suggestedFix: "해시맵, 정렬 + 이진 탐색, 또는 다른 자료구조를 고려하세요."
                    ));
                }
            }

            // LINQ의 비효율적 사용 탐지
            if (Regex.IsMatch(content, @"\.Where\([^)]+\)\.Count\(\)"))
            {
                issues.Add(CreateIssue(
                    "비효율적 LINQ 사용",
                    ".Where().Count() 대신 .Count(predicate)를 사용하세요.",
                    IssueSeverity.Minor,
                    IssueCategory.Performance,
                    filePath: file.RelativePath,
                    suggestedFix: ".Count(x => condition) 형태로 변경하세요.",
                    isQuickWin: true
                ));
            }

            // ToList() 후 First() 패턴
            if (Regex.IsMatch(content, @"\.ToList\(\)\.First"))
            {
                issues.Add(CreateIssue(
                    "불필요한 ToList() 호출",
                    ".ToList().First()는 전체 컬렉션을 메모리에 로드합니다.",
                    IssueSeverity.Minor,
                    IssueCategory.Performance,
                    filePath: file.RelativePath,
                    suggestedFix: ".First() 또는 .FirstOrDefault()를 직접 호출하세요.",
                    isQuickWin: true
                ));
            }
        }

        if (nestedLoopCount == 0)
        {
            strengths.Add("복잡한 중첩 루프 없음");
        }
    }

    private void AnalyzeDatabasePatterns(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var hasRepository = false;
        var hasNPlusOne = false;

        foreach (var file in context.SourceFiles.Where(f => f.Extension == ".cs"))
        {
            var content = file.Content;

            // Repository 패턴 사용 확인
            if (content.Contains("IRepository") || content.Contains("Repository<"))
            {
                hasRepository = true;
            }

            // N+1 쿼리 패턴 탐지 (루프 내 DB 호출)
            if (Regex.IsMatch(content, @"foreach[^{]+\{[^}]*(FindAsync|QueryAsync|GetAsync|ExecuteAsync)"))
            {
                hasNPlusOne = true;
                issues.Add(CreateIssue(
                    "N+1 쿼리 의심",
                    "루프 내에서 데이터베이스 호출이 감지되었습니다. N+1 쿼리 문제일 수 있습니다.",
                    IssueSeverity.Major,
                    IssueCategory.Performance,
                    filePath: file.RelativePath,
                    suggestedFix: "Include/ThenInclude로 Eager Loading하거나, 한 번의 쿼리로 모든 데이터를 가져오세요.",
                    fixCode: @"// Before: N+1 쿼리
foreach (var user in users)
{
    user.Posts = await _db.GetPostsByUserIdAsync(user.Id);
}

// After: Eager Loading
var users = await _db.Users
    .Include(u => u.Posts)
    .ToListAsync();"
                ));
            }

            // 무제한 쿼리 탐지
            if (Regex.IsMatch(content, @"\.ToListAsync\(\)") &&
                !Regex.IsMatch(content, @"\.Take\(|\.Skip\(|\.Paginate"))
            {
                // 이미 다른 곳에서 제한되지 않은 경우
                if (!content.Contains("Take(") && !content.Contains("limit"))
                {
                    issues.Add(CreateIssue(
                        "무제한 쿼리 가능성",
                        "페이지네이션 없이 전체 데이터를 로드하고 있을 수 있습니다.",
                        IssueSeverity.Minor,
                        IssueCategory.Performance,
                        filePath: file.RelativePath,
                        suggestedFix: ".Take(limit)를 추가하거나 커서 기반 페이지네이션을 구현하세요."
                    ));
                    break;
                }
            }
        }

        if (hasRepository)
        {
            strengths.Add("Repository 패턴으로 데이터 접근 추상화");
        }

        if (!hasNPlusOne)
        {
            strengths.Add("N+1 쿼리 패턴 감지되지 않음");
        }
    }

    private void AnalyzeAsyncUsage(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var asyncMethodCount = 0;
        var configureAwaitCount = 0;
        var parallelUsage = false;

        foreach (var file in context.SourceFiles.Where(f => f.Extension == ".cs"))
        {
            var content = file.Content;

            // async 메서드 카운트
            asyncMethodCount += Regex.Matches(content, @"async\s+Task").Count;

            // ConfigureAwait 사용 확인 (라이브러리 코드에서 중요)
            configureAwaitCount += Regex.Matches(content, @"ConfigureAwait\(false\)").Count;

            // 병렬 처리 확인
            if (content.Contains("Task.WhenAll") || content.Contains("Parallel.") || content.Contains("AsParallel"))
            {
                parallelUsage = true;
            }

            // async void 탐지 (이벤트 핸들러 제외)
            if (Regex.IsMatch(content, @"async\s+void\s+(?!.*Handler|.*Event)"))
            {
                issues.Add(CreateIssue(
                    "async void 사용",
                    "async void는 예외 처리가 어렵습니다. async Task를 사용하세요.",
                    IssueSeverity.Major,
                    IssueCategory.Performance,
                    filePath: file.RelativePath,
                    suggestedFix: "반환 타입을 async Task로 변경하세요."
                ));
            }

            // .Result 또는 .Wait() 탐지 (데드락 위험)
            if (Regex.IsMatch(content, @"\.(Result|Wait\(\))"))
            {
                issues.Add(CreateIssue(
                    "동기 블로킹 호출",
                    ".Result 또는 .Wait()는 데드락을 유발할 수 있습니다.",
                    IssueSeverity.Major,
                    IssueCategory.Performance,
                    filePath: file.RelativePath,
                    suggestedFix: "await를 사용하거나 GetAwaiter().GetResult()를 사용하세요 (진입점에서만)."
                ));
            }
        }

        if (asyncMethodCount > 0)
        {
            strengths.Add($"비동기 프로그래밍 활용 ({asyncMethodCount}개 async 메서드)");
        }

        if (parallelUsage)
        {
            strengths.Add("병렬 처리 활용 (Task.WhenAll/Parallel)");
        }

        // 라이브러리 코드에서 ConfigureAwait 권장
        var isLibrary = context.Metadata.ProjectType == ProjectType.DotNetLibrary;
        if (isLibrary && configureAwaitCount == 0 && asyncMethodCount > 5)
        {
            issues.Add(CreateIssue(
                "ConfigureAwait(false) 누락",
                "라이브러리 코드에서 ConfigureAwait(false)를 사용하면 데드락을 방지할 수 있습니다.",
                IssueSeverity.Minor,
                IssueCategory.Performance,
                suggestedFix: "await 뒤에 .ConfigureAwait(false)를 추가하세요."
            ));
        }
    }

    private void AnalyzeMemoryPatterns(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var disposableUsage = false;
        var stringBuilderUsage = false;

        foreach (var file in context.SourceFiles.Where(f => f.Extension == ".cs"))
        {
            var content = file.Content;

            // IDisposable 구현 확인
            if (content.Contains(": IDisposable") || content.Contains(", IDisposable"))
            {
                disposableUsage = true;
            }

            // using 문 사용 확인
            if (content.Contains("using var") || content.Contains("using ("))
            {
                disposableUsage = true;
            }

            // StringBuilder 사용 확인
            if (content.Contains("StringBuilder"))
            {
                stringBuilderUsage = true;
            }

            // 문자열 연결 루프 탐지
            if (Regex.IsMatch(content, @"(for|foreach|while)[^{]*\{[^}]*\+=[^}]*"""))
            {
                issues.Add(CreateIssue(
                    "루프 내 문자열 연결",
                    "루프에서 += 로 문자열을 연결하면 성능이 저하됩니다.",
                    IssueSeverity.Minor,
                    IssueCategory.Performance,
                    filePath: file.RelativePath,
                    suggestedFix: "StringBuilder를 사용하거나 string.Join()을 사용하세요.",
                    isQuickWin: true
                ));
            }

            // 대용량 배열 할당 탐지
            if (Regex.IsMatch(content, @"new\s+(byte|char|int)\s*\[\s*\d{6,}\s*\]"))
            {
                issues.Add(CreateIssue(
                    "대용량 배열 할당",
                    "대용량 배열은 LOH(Large Object Heap)에 할당되어 GC 압력을 높입니다.",
                    IssueSeverity.Minor,
                    IssueCategory.Performance,
                    filePath: file.RelativePath,
                    suggestedFix: "ArrayPool<T>를 사용하거나 스트리밍 처리를 고려하세요."
                ));
            }
        }

        if (disposableUsage)
        {
            strengths.Add("리소스 정리를 위한 using/IDisposable 사용");
        }

        if (stringBuilderUsage)
        {
            strengths.Add("StringBuilder로 효율적인 문자열 처리");
        }
    }

    private void AnalyzeCachingStrategy(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var hasMemoryCache = false;
        var hasDistributedCache = false;

        foreach (var file in context.SourceFiles.Where(f => f.Extension == ".cs"))
        {
            var content = file.Content;

            // IMemoryCache 사용 확인
            if (content.Contains("IMemoryCache") || content.Contains("MemoryCache"))
            {
                hasMemoryCache = true;
            }

            // IDistributedCache 사용 확인
            if (content.Contains("IDistributedCache") || content.Contains("Redis"))
            {
                hasDistributedCache = true;
            }
        }

        // 캐시 패키지 확인
        var deps = context.Metadata.Dependencies;
        var hasCachePackage = deps.Any(d =>
            d.Name.Contains("Cache", StringComparison.OrdinalIgnoreCase) ||
            d.Name.Contains("Redis", StringComparison.OrdinalIgnoreCase));

        if (hasMemoryCache || hasDistributedCache || hasCachePackage)
        {
            strengths.Add("캐싱 전략 구현됨");
        }
        else
        {
            // 웹 프로젝트인 경우만 권장
            if (context.Metadata.ProjectType == ProjectType.DotNetWeb)
            {
                issues.Add(CreateIssue(
                    "캐싱 전략 없음",
                    "캐싱이 구현되지 않았습니다. 반복되는 조회에 캐싱을 적용하세요.",
                    IssueSeverity.Minor,
                    IssueCategory.Performance,
                    suggestedFix: "IMemoryCache 또는 IDistributedCache를 사용하세요."
                ));
            }
        }
    }
}
