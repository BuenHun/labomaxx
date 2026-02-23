using LaboMax.CLI.Models;

namespace LaboMax.CLI.Analyzers;

/// <summary>
/// Phase 1: Structural Audit (구조 감사)
/// - 아키텍처 패턴 식별
/// - 의존성 그래프 분석
/// - 디렉토리 구조 평가
/// - 설정 관리 검토
/// - 빌드/툴체인 평가
/// - API 계약 설계 검토
/// </summary>
public sealed class Phase01_StructuralAnalyzer : PhaseAnalyzerBase
{
    public override int PhaseNumber => 1;
    public override string PhaseName => "Structural Audit";
    public override string Description => "프로젝트 구조 및 아키텍처 분석";

    protected override async Task AnalyzeCoreAsync(
        AnalysisContext context,
        List<Issue> issues,
        List<string> strengths,
        CancellationToken ct)
    {
        await Task.Run(() =>
        {
            AnalyzeDirectoryStructure(context, issues, strengths);
            AnalyzeProjectFiles(context, issues, strengths);
            AnalyzeConfiguration(context, issues, strengths);
            AnalyzeDependencies(context, issues, strengths);
            AnalyzeBuildToolchain(context, issues, strengths);
        }, ct);
    }

    private void AnalyzeDirectoryStructure(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var srcDir = Path.Combine(context.ProjectPath, "src");
        var testsDir = Path.Combine(context.ProjectPath, "tests");
        var docsDir = Path.Combine(context.ProjectPath, "docs");

        // 소스 디렉토리 구조 확인
        if (Directory.Exists(srcDir))
        {
            strengths.Add("src/ 디렉토리로 소스 코드 분리됨 - 좋은 구조");
        }
        else
        {
            var hasSrc = context.SourceFiles.Any();
            if (hasSrc)
            {
                issues.Add(CreateIssue(
                    "소스 코드 구조화 필요",
                    "src/ 디렉토리 없이 소스 파일이 루트에 분산되어 있습니다. 도메인 또는 레이어 기반 구조를 권장합니다.",
                    IssueSeverity.Minor,
                    IssueCategory.Architecture,
                    suggestedFix: "src/ 디렉토리를 생성하고 소스 코드를 이동하세요.",
                    isQuickWin: true
                ));
            }
        }

        // 테스트 디렉토리 확인
        if (Directory.Exists(testsDir) || context.TestFiles.Count > 0)
        {
            strengths.Add("테스트 프로젝트/디렉토리 존재");
        }
        else
        {
            issues.Add(CreateIssue(
                "테스트 디렉토리 누락",
                "테스트 코드가 없거나 tests/ 디렉토리가 없습니다. 테스트는 필수입니다.",
                IssueSeverity.Major,
                IssueCategory.Architecture,
                suggestedFix: "tests/ 디렉토리를 생성하고 단위 테스트를 추가하세요."
            ));
        }

        // docs 디렉토리 확인
        if (Directory.Exists(docsDir))
        {
            strengths.Add("문서화 디렉토리 존재 (docs/)");
        }

        // 디렉토리 깊이 분석
        var maxDepth = context.SourceFiles
            .Select(f => f.RelativePath.Count(c => c == Path.DirectorySeparatorChar || c == '/'))
            .DefaultIfEmpty(0)
            .Max();

        if (maxDepth > 8)
        {
            issues.Add(CreateIssue(
                "과도한 디렉토리 깊이",
                $"최대 디렉토리 깊이가 {maxDepth}입니다. 5-6 수준 이하를 권장합니다.",
                IssueSeverity.Minor,
                IssueCategory.Architecture,
                suggestedFix: "디렉토리 구조를 단순화하세요."
            ));
        }
        else if (maxDepth <= 5)
        {
            strengths.Add($"적절한 디렉토리 깊이 ({maxDepth} 수준)");
        }
    }

    private void AnalyzeProjectFiles(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var projectFiles = context.Metadata.ProjectFiles;

        if (projectFiles.Count == 0)
        {
            issues.Add(CreateIssue(
                "프로젝트 파일 없음",
                "표준 프로젝트 파일(.csproj, package.json 등)을 찾을 수 없습니다.",
                IssueSeverity.Major,
                IssueCategory.Architecture
            ));
            return;
        }

        // 솔루션 파일 확인 (.NET)
        if (context.Metadata.SolutionFile != null)
        {
            strengths.Add("솔루션 파일로 프로젝트 관리됨");
        }
        else if (projectFiles.Any(p => p.EndsWith(".csproj")))
        {
            if (projectFiles.Count(p => p.EndsWith(".csproj")) > 1)
            {
                issues.Add(CreateIssue(
                    "솔루션 파일 누락",
                    "여러 .csproj 파일이 있지만 .sln 파일이 없습니다.",
                    IssueSeverity.Minor,
                    IssueCategory.Architecture,
                    suggestedFix: "dotnet new sln 후 dotnet sln add로 프로젝트를 추가하세요.",
                    isQuickWin: true
                ));
            }
        }

        // 프로젝트 분리 확인
        if (projectFiles.Count >= 3)
        {
            strengths.Add($"적절한 프로젝트 분리 ({projectFiles.Count}개 프로젝트)");
        }
    }

    private void AnalyzeConfiguration(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var configFiles = context.ConfigFiles;

        // appsettings.json 또는 config 파일 확인
        var hasAppSettings = configFiles.Any(c =>
            c.Contains("appsettings") ||
            c.Contains("config.json") ||
            c.Contains(".env.example"));

        if (hasAppSettings)
        {
            strengths.Add("설정 파일 존재");
        }

        // .env.example 확인
        var hasEnvExample = File.Exists(Path.Combine(context.ProjectPath, ".env.example"));
        var hasEnv = File.Exists(Path.Combine(context.ProjectPath, ".env"));

        if (hasEnv && !hasEnvExample)
        {
            issues.Add(CreateIssue(
                ".env.example 누락",
                ".env 파일은 있지만 .env.example이 없습니다. 다른 개발자가 필요한 환경변수를 알 수 없습니다.",
                IssueSeverity.Minor,
                IssueCategory.Architecture,
                suggestedFix: ".env.example 파일을 생성하고 필요한 환경변수 목록을 포함하세요 (값은 제외).",
                isQuickWin: true
            ));
        }

        // 하드코딩된 설정 검사
        foreach (var file in context.SourceFiles.Take(100)) // 성능을 위해 제한
        {
            var content = file.Content;

            // API 키 패턴 검사
            if (System.Text.RegularExpressions.Regex.IsMatch(content,
                @"(api[_-]?key|apikey|secret|password)\s*[=:]\s*[""'][^""']{10,}[""']",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            {
                issues.Add(CreateIssue(
                    "하드코딩된 시크릿 의심",
                    "코드에 API 키 또는 비밀번호가 하드코딩되어 있을 수 있습니다.",
                    IssueSeverity.Critical,
                    IssueCategory.Architecture,
                    filePath: file.RelativePath,
                    suggestedFix: "환경변수나 시크릿 매니저를 사용하세요."
                ));
            }

            // 하드코딩된 URL 검사 (localhost 제외)
            if (System.Text.RegularExpressions.Regex.IsMatch(content,
                @"https?://(?!localhost)[a-zA-Z0-9.-]+\.[a-zA-Z]{2,}",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            {
                // 상수로 정의되어 있는지 확인
                if (!content.Contains("const") && !content.Contains("readonly"))
                {
                    issues.Add(CreateIssue(
                        "하드코딩된 URL",
                        "URL이 상수나 설정으로 분리되지 않고 하드코딩되어 있습니다.",
                        IssueSeverity.Minor,
                        IssueCategory.Architecture,
                        filePath: file.RelativePath,
                        suggestedFix: "설정 파일이나 상수로 URL을 분리하세요.",
                        isQuickWin: true
                    ));
                    break; // 하나만 보고
                }
            }
        }
    }

    private void AnalyzeDependencies(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var deps = context.Metadata.Dependencies;

        if (deps.Count == 0)
        {
            return;
        }

        // 의존성 개수 확인
        if (deps.Count > 50)
        {
            issues.Add(CreateIssue(
                "과도한 의존성",
                $"의존성이 {deps.Count}개입니다. 불필요한 패키지를 정리하세요.",
                IssueSeverity.Minor,
                IssueCategory.Architecture,
                suggestedFix: "사용하지 않는 패키지를 제거하세요."
            ));
        }
        else if (deps.Count <= 30)
        {
            strengths.Add($"적절한 의존성 수 ({deps.Count}개)");
        }

        // 보안 관련 패키지 확인
        var hasAuthPackage = deps.Any(d =>
            d.Name.Contains("Authentication", StringComparison.OrdinalIgnoreCase) ||
            d.Name.Contains("Identity", StringComparison.OrdinalIgnoreCase) ||
            d.Name.Contains("JWT", StringComparison.OrdinalIgnoreCase));

        if (hasAuthPackage)
        {
            strengths.Add("인증 관련 패키지 사용");
        }

        // 로깅 패키지 확인
        var hasLogging = deps.Any(d =>
            d.Name.Contains("Serilog", StringComparison.OrdinalIgnoreCase) ||
            d.Name.Contains("NLog", StringComparison.OrdinalIgnoreCase) ||
            d.Name.Contains("Log4", StringComparison.OrdinalIgnoreCase));

        if (hasLogging)
        {
            strengths.Add("구조화된 로깅 패키지 사용");
        }
    }

    private void AnalyzeBuildToolchain(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var projectPath = context.ProjectPath;

        // CI/CD 설정 확인
        var ciPaths = new[]
        {
            ".github/workflows",
            ".gitlab-ci.yml",
            "azure-pipelines.yml",
            "Jenkinsfile",
            ".circleci"
        };

        var hasCi = ciPaths.Any(p =>
            File.Exists(Path.Combine(projectPath, p)) ||
            Directory.Exists(Path.Combine(projectPath, p)));

        if (hasCi)
        {
            strengths.Add("CI/CD 파이프라인 설정됨");
        }
        else
        {
            issues.Add(CreateIssue(
                "CI/CD 설정 누락",
                "GitHub Actions, GitLab CI 등 CI/CD 설정이 없습니다.",
                IssueSeverity.Major,
                IssueCategory.Architecture,
                suggestedFix: ".github/workflows 디렉토리에 CI 워크플로우를 추가하세요."
            ));
        }

        // Docker 설정 확인
        if (File.Exists(Path.Combine(projectPath, "Dockerfile")) ||
            File.Exists(Path.Combine(projectPath, "docker-compose.yml")))
        {
            strengths.Add("Docker 컨테이너화 설정됨");
        }

        // .editorconfig 확인
        if (File.Exists(Path.Combine(projectPath, ".editorconfig")))
        {
            strengths.Add("EditorConfig로 코딩 스타일 통일");
        }
        else
        {
            issues.Add(CreateIssue(
                ".editorconfig 누락",
                "EditorConfig가 없어 팀 전체의 코딩 스타일이 일관되지 않을 수 있습니다.",
                IssueSeverity.Minor,
                IssueCategory.Architecture,
                suggestedFix: ".editorconfig 파일을 추가하세요.",
                isQuickWin: true
            ));
        }

        // .gitignore 확인
        if (File.Exists(Path.Combine(projectPath, ".gitignore")))
        {
            strengths.Add(".gitignore 설정됨");
        }
        else
        {
            issues.Add(CreateIssue(
                ".gitignore 누락",
                ".gitignore가 없어 불필요한 파일이 커밋될 수 있습니다.",
                IssueSeverity.Minor,
                IssueCategory.Architecture,
                suggestedFix: "프로젝트 타입에 맞는 .gitignore를 추가하세요.",
                isQuickWin: true
            ));
        }

        // README 확인
        if (File.Exists(Path.Combine(projectPath, "README.md")))
        {
            strengths.Add("README.md 문서 존재");
        }
        else
        {
            issues.Add(CreateIssue(
                "README.md 누락",
                "프로젝트 설명 문서가 없습니다.",
                IssueSeverity.Minor,
                IssueCategory.Architecture,
                suggestedFix: "README.md에 프로젝트 설명, 설치 방법, 사용법을 작성하세요.",
                isQuickWin: true
            ));
        }
    }
}
