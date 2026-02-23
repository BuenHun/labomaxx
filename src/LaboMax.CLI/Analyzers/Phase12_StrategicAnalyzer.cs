using System.Text.RegularExpressions;
using LaboMax.CLI.Models;

namespace LaboMax.CLI.Analyzers;

/// <summary>
/// Phase 12: CTO Strategic Assessment (전략적 평가)
/// - 기술 부채 인벤토리
/// - Build vs Buy 분석
/// - 운영 비용
/// - 팀 확장성
/// - 규정 준수
/// - 기술 레이더
/// </summary>
public sealed class Phase12_StrategicAnalyzer : PhaseAnalyzerBase
{
    public override int PhaseNumber => 12;
    public override string PhaseName => "Strategic Assessment";
    public override string Description => "기술 부채, 비용, 규정 준수, 전략적 평가";

    protected override async Task AnalyzeCoreAsync(
        AnalysisContext context,
        List<Issue> issues,
        List<string> strengths,
        CancellationToken ct)
    {
        await Task.Run(() =>
        {
            AnalyzeTechDebtInventory(context, issues, strengths);
            AnalyzeBuildVsBuy(context, issues, strengths);
            AnalyzeTeamScalability(context, issues, strengths);
            AnalyzeMigrationReadiness(context, issues, strengths);
            AnalyzeCompliance(context, issues, strengths);
            AnalyzeTechRadar(context, issues, strengths);
            AnalyzeOpenSourceStrategy(context, issues, strengths);
        }, ct);
    }

    private void AnalyzeTechDebtInventory(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var todoCount = 0;
        var fixmeCount = 0;
        var hackCount = 0;
        var deprecatedCount = 0;

        foreach (var file in context.SourceFiles)
        {
            var content = file.Content;

            // TODO/FIXME/HACK 카운트
            todoCount += Regex.Matches(content, @"//\s*TODO", RegexOptions.IgnoreCase).Count;
            fixmeCount += Regex.Matches(content, @"//\s*FIXME", RegexOptions.IgnoreCase).Count;
            hackCount += Regex.Matches(content, @"//\s*HACK", RegexOptions.IgnoreCase).Count;

            // Deprecated 사용
            deprecatedCount += Regex.Matches(content, @"\[Obsolete").Count;
        }

        // 기술 부채 요약
        var totalDebtMarkers = todoCount + fixmeCount + hackCount;

        if (totalDebtMarkers == 0)
        {
            strengths.Add("코드에 TODO/FIXME/HACK 마커 없음");
        }
        else if (totalDebtMarkers < 10)
        {
            strengths.Add($"낮은 기술 부채 마커 ({totalDebtMarkers}개)");
        }
        else if (totalDebtMarkers < 30)
        {
            issues.Add(CreateIssue(
                "중간 수준의 기술 부채",
                $"TODO: {todoCount}, FIXME: {fixmeCount}, HACK: {hackCount}개 발견",
                IssueSeverity.Minor,
                IssueCategory.Strategy,
                suggestedFix: "기술 부채 해소를 위한 스프린트를 계획하세요."
            ));
        }
        else
        {
            issues.Add(CreateIssue(
                "높은 기술 부채",
                $"총 {totalDebtMarkers}개의 기술 부채 마커가 있습니다.",
                IssueSeverity.Major,
                IssueCategory.Strategy,
                suggestedFix: "기술 부채 해소 로드맵을 수립하세요."
            ));
        }

        if (deprecatedCount > 5)
        {
            issues.Add(CreateIssue(
                "Deprecated 코드 다수 존재",
                $"{deprecatedCount}개의 [Obsolete] 마커가 있습니다.",
                IssueSeverity.Minor,
                IssueCategory.Strategy,
                suggestedFix: "deprecated 코드를 제거하거나 마이그레이션하세요."
            ));
        }
    }

    private void AnalyzeBuildVsBuy(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var customImplementations = new List<string>();

        foreach (var file in context.SourceFiles.Where(f => f.Extension == ".cs"))
        {
            var content = file.Content;

            // 직접 구현된 일반적인 기능 탐지
            // 1. 커스텀 로깅
            if (content.Contains("class CustomLogger") || content.Contains("class Logger :"))
            {
                customImplementations.Add("커스텀 로거");
            }

            // 2. 커스텀 캐시
            if (content.Contains("class Cache") && !content.Contains("IMemoryCache"))
            {
                customImplementations.Add("커스텀 캐시");
            }

            // 3. 커스텀 HTTP 클라이언트 래퍼
            if (Regex.IsMatch(content, @"class\s+\w*Http\w*Client"))
            {
                customImplementations.Add("커스텀 HTTP 클라이언트");
            }

            // 4. 커스텀 인증
            if (content.Contains("class JwtService") && !content.Contains("IdentityServer"))
            {
                customImplementations.Add("커스텀 JWT 처리");
            }
        }

        if (customImplementations.Count == 0)
        {
            strengths.Add("표준 라이브러리/서비스 활용");
        }
        else if (customImplementations.Count <= 2)
        {
            strengths.Add($"최소한의 커스텀 구현: {string.Join(", ", customImplementations)}");
        }
        else
        {
            issues.Add(CreateIssue(
                "과도한 커스텀 구현",
                $"검증된 라이브러리 대신 직접 구현: {string.Join(", ", customImplementations)}",
                IssueSeverity.Minor,
                IssueCategory.Strategy,
                suggestedFix: "검증된 오픈소스 또는 상용 솔루션으로 대체를 고려하세요."
            ));
        }

        // 주요 외부 서비스 의존성 분석
        var externalServices = new List<string>();
        foreach (var dep in context.Metadata.Dependencies)
        {
            if (dep.Name.Contains("AWS") || dep.Name.Contains("Azure") ||
                dep.Name.Contains("Google") || dep.Name.Contains("Firebase"))
            {
                externalServices.Add(dep.Name);
            }
        }

        if (externalServices.Count > 0)
        {
            strengths.Add($"클라우드 서비스 활용: {externalServices.Count}개");
        }
    }

    private void AnalyzeTeamScalability(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        // 코드베이스 크기 분석
        var totalFiles = context.SourceFiles.Count;
        var totalLines = context.SourceFiles.Sum(f => f.LineCount);

        // 모듈 분리 분석
        var projectCount = context.Metadata.ProjectFiles.Count;

        if (projectCount > 1)
        {
            strengths.Add($"{projectCount}개 프로젝트로 모듈 분리됨");
        }

        // 소유권 경계 분석
        var hasCodeowners = File.Exists(Path.Combine(context.ProjectPath, ".github", "CODEOWNERS")) ||
                            File.Exists(Path.Combine(context.ProjectPath, "CODEOWNERS"));

        if (hasCodeowners)
        {
            strengths.Add("CODEOWNERS 파일로 소유권 명시");
        }
        else if (totalFiles > 100)
        {
            issues.Add(CreateIssue(
                "CODEOWNERS 파일 없음",
                "팀 확장 시 코드 소유권이 불명확할 수 있습니다.",
                IssueSeverity.Minor,
                IssueCategory.Strategy,
                suggestedFix: "CODEOWNERS 파일을 생성하여 영역별 담당자를 지정하세요.",
                isQuickWin: true
            ));
        }

        // 대규모 파일 분석 (충돌 위험)
        var largeFiles = context.SourceFiles.Where(f => f.LineCount > 500).ToList();
        if (largeFiles.Count > 5)
        {
            issues.Add(CreateIssue(
                "대형 파일 다수 존재",
                $"500줄 이상 파일이 {largeFiles.Count}개입니다. Merge 충돌 위험이 높습니다.",
                IssueSeverity.Minor,
                IssueCategory.Strategy,
                suggestedFix: "파일을 더 작은 모듈로 분리하세요."
            ));
        }
    }

    private void AnalyzeMigrationReadiness(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        // 벤더 종속성 분석
        var vendorLockIn = new List<string>();

        foreach (var dep in context.Metadata.Dependencies)
        {
            // 특정 클라우드 종속
            if (dep.Name.StartsWith("AWSSDK.")) vendorLockIn.Add("AWS");
            if (dep.Name.StartsWith("Azure.")) vendorLockIn.Add("Azure");
            if (dep.Name.StartsWith("Google.")) vendorLockIn.Add("GCP");
        }

        var uniqueVendors = vendorLockIn.Distinct().ToList();
        if (uniqueVendors.Count == 1)
        {
            strengths.Add($"단일 클라우드 ({uniqueVendors[0]}) 표준화");
        }
        else if (uniqueVendors.Count > 1)
        {
            issues.Add(CreateIssue(
                "멀티클라우드 종속성",
                $"여러 클라우드에 종속됨: {string.Join(", ", uniqueVendors)}",
                IssueSeverity.Info,
                IssueCategory.Strategy,
                suggestedFix: "의도적인 멀티클라우드가 아니라면 표준화를 고려하세요."
            ));
        }

        // 추상화 레이어 체크
        foreach (var file in context.SourceFiles.Where(f => f.Extension == ".cs"))
        {
            var content = file.Content;

            // Storage 추상화
            if (content.Contains("IStorageService") || content.Contains("IBlobStorage"))
            {
                strengths.Add("스토리지 서비스 추상화됨");
                break;
            }
        }
    }

    private void AnalyzeCompliance(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        // Audit 로깅 체크
        var hasAuditLog = false;
        foreach (var file in context.SourceFiles.Where(f => f.Extension == ".cs"))
        {
            if (file.Content.Contains("AuditLog") || file.Content.Contains("audit") ||
                file.Content.Contains("ActivityLog"))
            {
                hasAuditLog = true;
                break;
            }
        }

        if (hasAuditLog)
        {
            strengths.Add("감사 로깅 구현됨");
        }
        else
        {
            issues.Add(CreateIssue(
                "감사 로깅 없음",
                "규정 준수를 위해 주요 작업에 대한 감사 로깅이 필요합니다.",
                IssueSeverity.Minor,
                IssueCategory.Strategy,
                suggestedFix: "사용자 액션, 데이터 변경 등에 대한 감사 로그를 추가하세요."
            ));
        }

        // 개인정보 처리 체크
        foreach (var file in context.SourceFiles.Where(f => f.Extension == ".cs"))
        {
            var content = file.Content;

            // PII 마스킹 체크
            if (content.Contains("mask") || content.Contains("Redact") ||
                content.Contains("Anonymize"))
            {
                strengths.Add("PII 마스킹/익명화 구현");
                break;
            }
        }

        // GDPR/데이터 삭제 체크
        foreach (var file in context.SourceFiles.Where(f => f.Extension == ".cs"))
        {
            if (file.Content.Contains("DeleteUserData") || file.Content.Contains("GDPR") ||
                file.Content.Contains("RightToBeForget"))
            {
                strengths.Add("데이터 삭제 권한 구현 (GDPR)");
                break;
            }
        }

        // 라이선스 파일 체크
        var hasLicense = File.Exists(Path.Combine(context.ProjectPath, "LICENSE")) ||
                         File.Exists(Path.Combine(context.ProjectPath, "LICENSE.md"));

        if (hasLicense)
        {
            strengths.Add("라이선스 명시됨");
        }
    }

    private void AnalyzeTechRadar(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var modernPatterns = 0;
        var legacyPatterns = 0;

        foreach (var dep in context.Metadata.Dependencies)
        {
            var name = dep.Name.ToLowerInvariant();

            // 현대적 패턴
            if (name.Contains("opentelemetry") || name.Contains("grpc") ||
                name.Contains("graphql") || name.Contains("dapr"))
            {
                modernPatterns++;
            }

            // 레거시 패턴
            if (name.Contains("wcf") || name.Contains("webforms") ||
                name.Contains("silverlight"))
            {
                legacyPatterns++;
            }
        }

        foreach (var framework in context.Metadata.Frameworks)
        {
            // 최신 프레임워크 사용 체크
            if (framework.Contains("net8") || framework.Contains("net7"))
            {
                strengths.Add($"최신 .NET 버전 사용 ({framework})");
            }
            else if (framework.Contains("net48") || framework.Contains("netstandard"))
            {
                issues.Add(CreateIssue(
                    "구버전 .NET 사용",
                    $"{framework}는 최신 기능을 사용할 수 없습니다.",
                    IssueSeverity.Minor,
                    IssueCategory.Strategy,
                    suggestedFix: ".NET 8로 마이그레이션을 고려하세요."
                ));
            }
        }

        if (modernPatterns > 2)
        {
            strengths.Add("현대적 기술 스택 (OpenTelemetry, gRPC 등)");
        }

        if (legacyPatterns > 0)
        {
            issues.Add(CreateIssue(
                "레거시 기술 사용",
                "WCF, WebForms 등 레거시 기술이 감지되었습니다.",
                IssueSeverity.Minor,
                IssueCategory.Strategy,
                suggestedFix: "현대적 대안으로 마이그레이션을 계획하세요."
            ));
        }
    }

    private void AnalyzeOpenSourceStrategy(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        // 라이선스 호환성 체크
        var potentialGplDeps = new List<string>();

        foreach (var dep in context.Metadata.Dependencies)
        {
            // GPL 라이선스 위험 패키지 (예시)
            // 실제로는 NuGet API를 통해 라이선스 정보를 조회해야 함
            if (dep.Name.Contains("GPL", StringComparison.OrdinalIgnoreCase))
            {
                potentialGplDeps.Add(dep.Name);
            }
        }

        if (potentialGplDeps.Count > 0)
        {
            issues.Add(CreateIssue(
                "GPL 라이선스 의존성 주의",
                $"GPL 의존성 가능성: {string.Join(", ", potentialGplDeps)}",
                IssueSeverity.Info,
                IssueCategory.Strategy,
                suggestedFix: "라이선스 호환성을 검토하세요."
            ));
        }

        // 의존성 건전성 체크
        var deps = context.Metadata.Dependencies;
        if (deps.Count > 50)
        {
            issues.Add(CreateIssue(
                "과도한 의존성",
                $"{deps.Count}개의 직접 의존성이 있습니다.",
                IssueSeverity.Minor,
                IssueCategory.Strategy,
                suggestedFix: "불필요한 의존성을 제거하세요."
            ));
        }
        else if (deps.Count < 30)
        {
            strengths.Add("관리 가능한 의존성 수");
        }
    }
}
