using System.Text.RegularExpressions;
using LaboMax.CLI.Models;

namespace LaboMax.CLI.Analyzers;

/// <summary>
/// Phase 7: Developer Experience & Maintainability (개발자 경험)
/// - 문서화 품질 (README, API docs, ADRs)
/// - 로컬 개발 환경
/// - 온보딩 경로
/// - IDE 지원
/// - Git 워크플로우
/// - 의존성 관리
/// </summary>
public sealed class Phase07_DeveloperExperienceAnalyzer : PhaseAnalyzerBase
{
    public override int PhaseNumber => 7;
    public override string PhaseName => "Developer Experience";
    public override string Description => "개발자 경험, 문서화, 온보딩 분석";

    protected override async Task AnalyzeCoreAsync(
        AnalysisContext context,
        List<Issue> issues,
        List<string> strengths,
        CancellationToken ct)
    {
        await Task.Run(() =>
        {
            AnalyzeDocumentation(context, issues, strengths);
            AnalyzeLocalDevelopment(context, issues, strengths);
            AnalyzeOnboarding(context, issues, strengths);
            AnalyzeIdeSupport(context, issues, strengths);
            AnalyzeGitWorkflow(context, issues, strengths);
            AnalyzeDependencyManagement(context, issues, strengths);
            AnalyzeCodeGeneration(context, issues, strengths);
        }, ct);
    }

    private void AnalyzeDocumentation(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var readme = Path.Combine(context.ProjectPath, "README.md");

        if (!File.Exists(readme))
        {
            issues.Add(CreateIssue(
                "README.md 파일 없음",
                "프로젝트에 README가 없어 신규 개발자가 시작하기 어렵습니다.",
                IssueSeverity.Major,
                IssueCategory.DeveloperExperience,
                suggestedFix: "README.md를 생성하세요.",
                fixCode: GenerateReadmeTemplate(context),
                isQuickWin: true
            ));
            return;
        }

        var content = File.ReadAllText(readme);
        var readmeScore = 0;

        // 필수 섹션 체크
        if (content.Length > 500)
        {
            readmeScore += 2;
        }
        else
        {
            issues.Add(CreateIssue(
                "README.md가 너무 짧음",
                "README에 충분한 정보가 없습니다.",
                IssueSeverity.Minor,
                IssueCategory.DeveloperExperience,
                filePath: "README.md"
            ));
        }

        // Quick Start 섹션
        if (content.Contains("Quick Start") || content.Contains("Getting Started") ||
            content.Contains("빠른 시작") || content.Contains("시작하기"))
        {
            strengths.Add("README에 Quick Start 가이드 포함");
            readmeScore += 2;
        }
        else
        {
            issues.Add(CreateIssue(
                "Quick Start 섹션 누락",
                "README에 빠른 시작 가이드가 없습니다.",
                IssueSeverity.Minor,
                IssueCategory.DeveloperExperience,
                filePath: "README.md",
                suggestedFix: "## Quick Start 섹션을 추가하세요."
            ));
        }

        // 코드 예제
        if (content.Contains("```"))
        {
            strengths.Add("README에 코드 예제 포함");
            readmeScore++;
        }

        // 아키텍처 다이어그램
        if (content.Contains("```mermaid") || content.Contains("![") ||
            content.Contains("Architecture") || content.Contains("아키텍처"))
        {
            strengths.Add("README에 아키텍처 설명 포함");
            readmeScore++;
        }

        // 배지 (CI 상태, 커버리지 등)
        if (Regex.IsMatch(content, @"\[!\[.*\]\(.*badge.*\)\]"))
        {
            strengths.Add("README에 상태 배지 포함");
            readmeScore++;
        }

        if (readmeScore >= 5)
        {
            strengths.Add("README.md 품질 우수");
        }

        // API 문서 체크
        var docsDir = Path.Combine(context.ProjectPath, "docs");
        if (Directory.Exists(docsDir))
        {
            strengths.Add("docs/ 디렉토리에 추가 문서 존재");

            // ADR 체크
            var adrDir = Path.Combine(docsDir, "adr");
            if (Directory.Exists(adrDir))
            {
                strengths.Add("Architecture Decision Records (ADRs) 작성됨");
            }
        }

        // CHANGELOG 체크
        if (File.Exists(Path.Combine(context.ProjectPath, "CHANGELOG.md")))
        {
            strengths.Add("CHANGELOG.md로 버전 이력 관리");
        }

        // LICENSE 체크
        if (File.Exists(Path.Combine(context.ProjectPath, "LICENSE")) ||
            File.Exists(Path.Combine(context.ProjectPath, "LICENSE.md")))
        {
            strengths.Add("라이선스 명시됨");
        }
    }

    private void AnalyzeLocalDevelopment(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        // One-command setup 체크
        var makefile = Path.Combine(context.ProjectPath, "Makefile");
        var scriptsDir = Path.Combine(context.ProjectPath, "scripts");
        var devSetupScript = Path.Combine(scriptsDir, "dev-setup.ps1");
        var devSetupSh = Path.Combine(scriptsDir, "dev-setup.sh");

        var hasOneCommandSetup = File.Exists(makefile) ||
                                  File.Exists(devSetupScript) ||
                                  File.Exists(devSetupSh);

        if (hasOneCommandSetup)
        {
            strengths.Add("One-command 개발 환경 설정 가능");
        }
        else
        {
            issues.Add(CreateIssue(
                "One-command 셋업 스크립트 없음",
                "개발 환경 설정을 자동화하는 스크립트가 없습니다.",
                IssueSeverity.Minor,
                IssueCategory.DeveloperExperience,
                suggestedFix: "Makefile 또는 scripts/dev-setup.ps1을 생성하세요.",
                isQuickWin: true
            ));
        }

        // docker-compose로 개발 환경 체크
        var dockerCompose = Path.Combine(context.ProjectPath, "docker-compose.yml");
        var devCompose = Path.Combine(context.ProjectPath, "docker-compose.dev.yml");
        if (File.Exists(dockerCompose) || File.Exists(devCompose))
        {
            strengths.Add("Docker Compose로 개발 환경 구성 가능");
        }

        // Hot reload 설정 체크 (dotnet watch, nodemon 등)
        foreach (var file in context.SourceFiles.Take(50))
        {
            if (file.Content.Contains("dotnet watch") ||
                file.Content.Contains("nodemon") ||
                file.Content.Contains("hot-reload"))
            {
                strengths.Add("Hot reload 설정됨");
                break;
            }
        }

        // .env.example 체크
        if (File.Exists(Path.Combine(context.ProjectPath, ".env.example")))
        {
            strengths.Add(".env.example로 환경변수 문서화");
        }
    }

    private void AnalyzeOnboarding(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        // CONTRIBUTING.md 체크
        var contributing = Path.Combine(context.ProjectPath, "CONTRIBUTING.md");
        if (File.Exists(contributing))
        {
            strengths.Add("CONTRIBUTING.md 기여 가이드 존재");
        }
        else
        {
            issues.Add(CreateIssue(
                "CONTRIBUTING.md 없음",
                "기여 가이드가 없어 외부 기여자가 참여하기 어렵습니다.",
                IssueSeverity.Minor,
                IssueCategory.DeveloperExperience,
                suggestedFix: "CONTRIBUTING.md 파일을 생성하세요.",
                isQuickWin: true
            ));
        }

        // PR 템플릿 체크
        var prTemplate = Path.Combine(context.ProjectPath, ".github", "pull_request_template.md");
        var prTemplateAlt = Path.Combine(context.ProjectPath, ".github", "PULL_REQUEST_TEMPLATE.md");
        if (File.Exists(prTemplate) || File.Exists(prTemplateAlt))
        {
            strengths.Add("PR 템플릿 설정됨");
        }

        // Issue 템플릿 체크
        var issueTemplatesDir = Path.Combine(context.ProjectPath, ".github", "ISSUE_TEMPLATE");
        if (Directory.Exists(issueTemplatesDir))
        {
            strengths.Add("Issue 템플릿 설정됨");
        }

        // CODE_OF_CONDUCT.md 체크
        if (File.Exists(Path.Combine(context.ProjectPath, "CODE_OF_CONDUCT.md")))
        {
            strengths.Add("행동 강령 문서화됨");
        }
    }

    private void AnalyzeIdeSupport(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        // EditorConfig 체크
        if (File.Exists(Path.Combine(context.ProjectPath, ".editorconfig")))
        {
            strengths.Add(".editorconfig로 코딩 스타일 통일");
        }
        else
        {
            issues.Add(CreateIssue(
                ".editorconfig 없음",
                "EditorConfig가 없으면 팀원 간 코딩 스타일이 달라질 수 있습니다.",
                IssueSeverity.Minor,
                IssueCategory.DeveloperExperience,
                suggestedFix: ".editorconfig 파일을 생성하세요.",
                fixCode: GenerateEditorConfig(),
                isQuickWin: true
            ));
        }

        // VS Code 설정 체크
        var vscodeDir = Path.Combine(context.ProjectPath, ".vscode");
        if (Directory.Exists(vscodeDir))
        {
            strengths.Add("VS Code 설정 공유됨");

            // 추천 확장 체크
            if (File.Exists(Path.Combine(vscodeDir, "extensions.json")))
            {
                strengths.Add("VS Code 추천 확장 목록 제공");
            }

            // 디버그 설정 체크
            if (File.Exists(Path.Combine(vscodeDir, "launch.json")))
            {
                strengths.Add("VS Code 디버그 설정 제공");
            }
        }

        // .gitattributes 체크
        if (File.Exists(Path.Combine(context.ProjectPath, ".gitattributes")))
        {
            strengths.Add(".gitattributes로 줄 끝 처리 일관성 유지");
        }
    }

    private void AnalyzeGitWorkflow(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        // Git hooks 체크 (Husky 등)
        var huskyDir = Path.Combine(context.ProjectPath, ".husky");
        var gitHooksDir = Path.Combine(context.ProjectPath, ".git", "hooks");
        var packageJson = Path.Combine(context.ProjectPath, "package.json");

        if (Directory.Exists(huskyDir))
        {
            strengths.Add("Husky로 Git hooks 관리");
        }

        if (File.Exists(packageJson))
        {
            var content = File.ReadAllText(packageJson);
            if (content.Contains("lint-staged"))
            {
                strengths.Add("lint-staged로 커밋 전 린팅 자동화");
            }

            if (content.Contains("commitlint") || content.Contains("conventional-changelog"))
            {
                strengths.Add("Conventional Commits 적용");
            }
        }

        // .gitignore 체크
        var gitignore = Path.Combine(context.ProjectPath, ".gitignore");
        if (File.Exists(gitignore))
        {
            var content = File.ReadAllText(gitignore);

            // 필수 패턴 체크
            var requiredPatterns = new[] { "node_modules", "bin", "obj", ".env", "*.log" };
            var missingPatterns = requiredPatterns.Where(p =>
                !content.Contains(p, StringComparison.OrdinalIgnoreCase)).ToList();

            if (missingPatterns.Count == 0)
            {
                strengths.Add(".gitignore 완성도 높음");
            }
            else if (missingPatterns.Count > 2)
            {
                issues.Add(CreateIssue(
                    ".gitignore에 필수 패턴 누락",
                    $"다음 패턴이 누락됨: {string.Join(", ", missingPatterns)}",
                    IssueSeverity.Minor,
                    IssueCategory.DeveloperExperience,
                    filePath: ".gitignore",
                    isQuickWin: true
                ));
            }
        }
        else
        {
            issues.Add(CreateIssue(
                ".gitignore 파일 없음",
                "버전 관리에서 제외할 파일이 정의되지 않았습니다.",
                IssueSeverity.Major,
                IssueCategory.DeveloperExperience,
                suggestedFix: ".gitignore 파일을 생성하세요.",
                isQuickWin: true
            ));
        }
    }

    private void AnalyzeDependencyManagement(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        // Dependabot / Renovate 체크
        var dependabot = Path.Combine(context.ProjectPath, ".github", "dependabot.yml");
        var renovate = Path.Combine(context.ProjectPath, "renovate.json");

        if (File.Exists(dependabot) || File.Exists(renovate))
        {
            strengths.Add("자동 의존성 업데이트 설정됨 (Dependabot/Renovate)");
        }
        else
        {
            issues.Add(CreateIssue(
                "자동 의존성 업데이트 없음",
                "Dependabot이나 Renovate를 설정하면 보안 업데이트를 자동으로 받을 수 있습니다.",
                IssueSeverity.Minor,
                IssueCategory.DeveloperExperience,
                suggestedFix: ".github/dependabot.yml을 생성하세요.",
                fixCode: GenerateDependabotConfig(),
                isQuickWin: true
            ));
        }

        // Lock 파일 체크
        var hasLockFile = File.Exists(Path.Combine(context.ProjectPath, "package-lock.json")) ||
                          File.Exists(Path.Combine(context.ProjectPath, "yarn.lock")) ||
                          File.Exists(Path.Combine(context.ProjectPath, "pnpm-lock.yaml")) ||
                          File.Exists(Path.Combine(context.ProjectPath, "packages.lock.json"));

        if (hasLockFile)
        {
            strengths.Add("의존성 Lock 파일로 버전 고정");
        }

        // Directory.Packages.props 체크 (Central Package Management)
        if (File.Exists(Path.Combine(context.ProjectPath, "Directory.Packages.props")))
        {
            strengths.Add("Central Package Management로 버전 일원화");
        }
    }

    private void AnalyzeCodeGeneration(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        // Scaffolding 도구 체크
        if (File.Exists(Path.Combine(context.ProjectPath, "plopfile.js")) ||
            File.Exists(Path.Combine(context.ProjectPath, ".hygen")))
        {
            strengths.Add("코드 생성 도구 (Plop/Hygen) 설정됨");
        }

        // Source Generator 체크 (.NET)
        if (context.Metadata.Dependencies.Any(d =>
            d.Name.Contains("SourceGenerator") || d.Name.Contains("Generators")))
        {
            strengths.Add(".NET Source Generator 활용");
        }
    }

    private static string GenerateReadmeTemplate(AnalysisContext context)
    {
        return $"""
            # {context.ProjectName}

            [![CI](https://github.com/your-org/{context.ProjectName}/actions/workflows/ci.yml/badge.svg)](...)
            [![Coverage](https://codecov.io/gh/your-org/{context.ProjectName}/badge.svg)](...)

            프로젝트 한 줄 설명을 여기에 작성하세요.

            ## Quick Start

            ```bash
            # Clone
            git clone https://github.com/your-org/{context.ProjectName}.git
            cd {context.ProjectName}

            # Setup (< 2 minutes)
            ./scripts/dev-setup.ps1  # Windows
            # 또는
            make dev                  # Linux/Mac

            # Run
            dotnet run
            ```

            ## Architecture

            ```
            ┌─────────────┐     ┌─────────────┐     ┌─────────────┐
            │   Client    │────▶│   API       │────▶│   Database  │
            │             │     │             │     │             │
            └─────────────┘     └─────────────┘     └─────────────┘
            ```

            ## Documentation

            - [API Reference](./docs/api.md)
            - [Architecture Decisions](./docs/adr/)
            - [Contributing Guide](./CONTRIBUTING.md)

            ## Development

            ```bash
            dotnet build      # Build
            dotnet test       # Test
            dotnet format     # Lint
            ```

            ## License

            MIT License
            """;
    }

    private static string GenerateEditorConfig()
    {
        return """
            # EditorConfig is awesome: https://EditorConfig.org
            root = true

            [*]
            indent_style = space
            indent_size = 4
            end_of_line = lf
            charset = utf-8
            trim_trailing_whitespace = true
            insert_final_newline = true

            [*.md]
            trim_trailing_whitespace = false

            [*.{yml,yaml}]
            indent_size = 2

            [*.{json,js,jsx,ts,tsx}]
            indent_size = 2

            [*.cs]
            indent_size = 4
            csharp_new_line_before_open_brace = all
            csharp_indent_case_contents = true
            """;
    }

    private static string GenerateDependabotConfig()
    {
        return """
            # .github/dependabot.yml
            version: 2
            updates:
              - package-ecosystem: "nuget"
                directory: "/"
                schedule:
                  interval: "weekly"
                open-pull-requests-limit: 10

              - package-ecosystem: "npm"
                directory: "/"
                schedule:
                  interval: "weekly"
                open-pull-requests-limit: 10

              - package-ecosystem: "docker"
                directory: "/"
                schedule:
                  interval: "weekly"

              - package-ecosystem: "github-actions"
                directory: "/"
                schedule:
                  interval: "weekly"
            """;
    }
}
