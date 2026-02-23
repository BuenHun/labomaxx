using System.Text.RegularExpressions;
using LaboMax.CLI.Models;

namespace LaboMax.CLI.Analyzers;

/// <summary>
/// Phase 6: DevOps & Infrastructure (인프라)
/// - CI/CD 파이프라인 분석
/// - 컨테이너 전략 (Docker)
/// - IaC (Infrastructure as Code)
/// - 환경 일관성
/// - 배포 전략
/// - 데이터베이스 마이그레이션
/// </summary>
public sealed class Phase06_DevOpsAnalyzer : PhaseAnalyzerBase
{
    public override int PhaseNumber => 6;
    public override string PhaseName => "DevOps & Infrastructure";
    public override string Description => "CI/CD, 컨테이너, IaC, 배포 전략 분석";

    protected override async Task AnalyzeCoreAsync(
        AnalysisContext context,
        List<Issue> issues,
        List<string> strengths,
        CancellationToken ct)
    {
        await Task.Run(() =>
        {
            AnalyzeCiCdPipeline(context, issues, strengths);
            AnalyzeDockerStrategy(context, issues, strengths);
            AnalyzeInfrastructureAsCode(context, issues, strengths);
            AnalyzeEnvironmentParity(context, issues, strengths);
            AnalyzeDeploymentStrategy(context, issues, strengths);
            AnalyzeDatabaseMigrations(context, issues, strengths);
            AnalyzeSecretsInjection(context, issues, strengths);
            AnalyzeAutoScaling(context, issues, strengths);
        }, ct);
    }

    private void AnalyzeCiCdPipeline(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var githubWorkflows = Path.Combine(context.ProjectPath, ".github", "workflows");
        var gitlabCi = Path.Combine(context.ProjectPath, ".gitlab-ci.yml");
        var azurePipelines = Path.Combine(context.ProjectPath, "azure-pipelines.yml");
        var jenkinsfile = Path.Combine(context.ProjectPath, "Jenkinsfile");

        var hasCi = Directory.Exists(githubWorkflows) || File.Exists(gitlabCi) ||
                    File.Exists(azurePipelines) || File.Exists(jenkinsfile);

        if (!hasCi)
        {
            issues.Add(CreateIssue(
                "CI/CD 파이프라인 없음",
                "지속적 통합/배포 파이프라인이 설정되지 않았습니다.",
                IssueSeverity.Major,
                IssueCategory.DevOps,
                suggestedFix: "GitHub Actions, GitLab CI, 또는 Azure Pipelines를 설정하세요.",
                fixCode: GenerateGitHubActionsTemplate(),
                isQuickWin: true
            ));
            return;
        }

        strengths.Add("CI/CD 파이프라인 설정됨");

        // GitHub Actions 상세 분석
        if (Directory.Exists(githubWorkflows))
        {
            var workflowFiles = Directory.GetFiles(githubWorkflows, "*.yml")
                .Concat(Directory.GetFiles(githubWorkflows, "*.yaml"));

            foreach (var wf in workflowFiles)
            {
                var content = File.ReadAllText(wf);
                var fileName = Path.GetFileName(wf);

                // 필수 단계 체크
                var hasLint = content.Contains("lint") || content.Contains("eslint") || content.Contains("dotnet format");
                var hasTest = content.Contains("test") || content.Contains("pytest") || content.Contains("dotnet test");
                var hasBuild = content.Contains("build") || content.Contains("dotnet build") || content.Contains("npm run build");
                var hasSecurityScan = content.Contains("security") || content.Contains("snyk") ||
                                      content.Contains("trivy") || content.Contains("audit");

                if (!hasTest)
                {
                    issues.Add(CreateIssue(
                        "CI에 테스트 단계 누락",
                        $"워크플로우 {fileName}에 테스트 실행이 없습니다.",
                        IssueSeverity.Major,
                        IssueCategory.DevOps,
                        filePath: wf,
                        suggestedFix: "테스트 실행 단계를 추가하세요."
                    ));
                }
                else
                {
                    strengths.Add("CI에 테스트 단계 포함");
                }

                if (!hasSecurityScan)
                {
                    issues.Add(CreateIssue(
                        "CI에 보안 스캔 누락",
                        "보안 취약점 스캔이 CI 파이프라인에 없습니다.",
                        IssueSeverity.Minor,
                        IssueCategory.DevOps,
                        filePath: wf,
                        suggestedFix: "npm audit, snyk, 또는 trivy를 추가하세요."
                    ));
                }

                // 빌드 시간 체크 (timeout 설정)
                if (!content.Contains("timeout-minutes"))
                {
                    issues.Add(CreateIssue(
                        "CI 타임아웃 미설정",
                        "워크플로우에 타임아웃이 설정되지 않아 무한 실행될 수 있습니다.",
                        IssueSeverity.Minor,
                        IssueCategory.DevOps,
                        filePath: wf,
                        suggestedFix: "timeout-minutes: 30을 추가하세요.",
                        isQuickWin: true
                    ));
                }

                // 캐싱 사용 체크
                if (content.Contains("actions/cache") || content.Contains("cache:"))
                {
                    strengths.Add("CI 캐싱으로 빌드 속도 최적화");
                }
            }
        }
    }

    private void AnalyzeDockerStrategy(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var dockerfile = Path.Combine(context.ProjectPath, "Dockerfile");
        var dockerCompose = Path.Combine(context.ProjectPath, "docker-compose.yml");
        var dockerComposeAlt = Path.Combine(context.ProjectPath, "docker-compose.yaml");

        if (!File.Exists(dockerfile))
        {
            if (context.Metadata.ProjectType is ProjectType.DotNetWeb or ProjectType.NodeJs)
            {
                issues.Add(CreateIssue(
                    "Dockerfile 없음",
                    "웹 애플리케이션에 Dockerfile이 없어 컨테이너화가 어렵습니다.",
                    IssueSeverity.Minor,
                    IssueCategory.DevOps,
                    suggestedFix: "Dockerfile을 추가하세요.",
                    fixCode: GenerateDockerfileTemplate(context.Metadata.ProjectType),
                    isQuickWin: true
                ));
            }
            return;
        }

        var content = File.ReadAllText(dockerfile);
        strengths.Add("Docker 컨테이너화 설정됨");

        // Multi-stage build 체크
        var stageCount = Regex.Matches(content, @"^FROM\s+", RegexOptions.Multiline).Count;
        if (stageCount > 1)
        {
            strengths.Add("Docker 멀티스테이지 빌드 사용");
        }
        else
        {
            issues.Add(CreateIssue(
                "Docker 멀티스테이지 빌드 미사용",
                "멀티스테이지 빌드를 사용하면 이미지 크기를 줄일 수 있습니다.",
                IssueSeverity.Minor,
                IssueCategory.DevOps,
                filePath: "Dockerfile",
                suggestedFix: "멀티스테이지 빌드로 변환하세요."
            ));
        }

        // Non-root user 체크
        if (!content.Contains("USER ") || content.Contains("USER root"))
        {
            issues.Add(CreateIssue(
                "Docker root 사용자로 실행",
                "컨테이너가 root 권한으로 실행되어 보안 위험이 있습니다.",
                IssueSeverity.Major,
                IssueCategory.DevOps,
                filePath: "Dockerfile",
                suggestedFix: "non-root 사용자를 생성하고 USER 지시문을 추가하세요.",
                fixCode: "RUN adduser --disabled-password --gecos '' appuser\nUSER appuser"
            ));
        }
        else
        {
            strengths.Add("Docker non-root 사용자 설정됨");
        }

        // .dockerignore 체크
        if (!File.Exists(Path.Combine(context.ProjectPath, ".dockerignore")))
        {
            issues.Add(CreateIssue(
                ".dockerignore 파일 없음",
                ".dockerignore가 없으면 불필요한 파일이 이미지에 포함됩니다.",
                IssueSeverity.Minor,
                IssueCategory.DevOps,
                suggestedFix: ".dockerignore 파일을 생성하세요.",
                isQuickWin: true
            ));
        }

        // 최소 베이스 이미지 체크
        if (content.Contains("FROM node:") && !content.Contains("alpine") && !content.Contains("slim"))
        {
            issues.Add(CreateIssue(
                "Docker 이미지 크기 최적화 필요",
                "전체 Node 이미지 대신 alpine이나 slim 버전을 사용하세요.",
                IssueSeverity.Minor,
                IssueCategory.DevOps,
                filePath: "Dockerfile",
                suggestedFix: "FROM node:20-alpine 사용을 권장합니다."
            ));
        }

        // docker-compose 체크
        if (File.Exists(dockerCompose) || File.Exists(dockerComposeAlt))
        {
            strengths.Add("docker-compose로 멀티 컨테이너 오케스트레이션");
        }
    }

    private void AnalyzeInfrastructureAsCode(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var terraformDir = Path.Combine(context.ProjectPath, "terraform");
        var pulumiYaml = Path.Combine(context.ProjectPath, "Pulumi.yaml");
        var cdkJson = Path.Combine(context.ProjectPath, "cdk.json");
        var infraDir = Path.Combine(context.ProjectPath, "infra");

        var hasIaC = Directory.Exists(terraformDir) || File.Exists(pulumiYaml) ||
                     File.Exists(cdkJson) || Directory.Exists(infraDir);

        if (hasIaC)
        {
            strengths.Add("Infrastructure as Code 구현됨");

            // Terraform 상태 관리 체크
            if (Directory.Exists(terraformDir))
            {
                var tfFiles = Directory.GetFiles(terraformDir, "*.tf");
                var hasRemoteBackend = tfFiles.Any(f =>
                    File.ReadAllText(f).Contains("backend \""));

                if (!hasRemoteBackend)
                {
                    issues.Add(CreateIssue(
                        "Terraform 원격 백엔드 미설정",
                        "로컬 상태 파일은 팀 협업에 위험합니다.",
                        IssueSeverity.Major,
                        IssueCategory.DevOps,
                        filePath: "terraform/",
                        suggestedFix: "S3, Azure Blob, 또는 Terraform Cloud를 백엔드로 설정하세요."
                    ));
                }
            }
        }
    }

    private void AnalyzeEnvironmentParity(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        // .env.example 체크
        var envExample = Path.Combine(context.ProjectPath, ".env.example");
        if (File.Exists(envExample))
        {
            strengths.Add(".env.example로 환경변수 문서화");
        }
        else
        {
            var hasEnvFiles = Directory.GetFiles(context.ProjectPath, ".env*").Length > 0;
            if (hasEnvFiles)
            {
                issues.Add(CreateIssue(
                    ".env.example 파일 없음",
                    "필요한 환경변수가 문서화되지 않아 신규 개발자가 셋업하기 어렵습니다.",
                    IssueSeverity.Minor,
                    IssueCategory.DevOps,
                    suggestedFix: ".env.example 파일을 생성하세요.",
                    isQuickWin: true
                ));
            }
        }

        // appsettings 환경별 분리 체크
        var appsettingsFiles = Directory.GetFiles(context.ProjectPath, "appsettings*.json", SearchOption.AllDirectories);
        if (appsettingsFiles.Length > 1)
        {
            var hasDevSettings = appsettingsFiles.Any(f => f.Contains("Development"));
            var hasProdSettings = appsettingsFiles.Any(f => f.Contains("Production"));

            if (hasDevSettings || hasProdSettings)
            {
                strengths.Add("환경별 설정 파일 분리됨");
            }
        }
    }

    private void AnalyzeDeploymentStrategy(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var k8sDir = Path.Combine(context.ProjectPath, "k8s");
        var helmDir = Path.Combine(context.ProjectPath, "helm");
        var chartsDir = Path.Combine(context.ProjectPath, "charts");

        if (Directory.Exists(k8sDir) || Directory.Exists(helmDir) || Directory.Exists(chartsDir))
        {
            strengths.Add("Kubernetes 배포 설정됨");

            // Deployment 전략 체크
            var yamlFiles = new List<string>();
            if (Directory.Exists(k8sDir))
                yamlFiles.AddRange(Directory.GetFiles(k8sDir, "*.yaml", SearchOption.AllDirectories));
            if (Directory.Exists(helmDir))
                yamlFiles.AddRange(Directory.GetFiles(helmDir, "*.yaml", SearchOption.AllDirectories));

            foreach (var yaml in yamlFiles)
            {
                var content = File.ReadAllText(yaml);

                // Rolling Update 전략 체크
                if (content.Contains("strategy:") &&
                    (content.Contains("RollingUpdate") || content.Contains("rollingUpdate")))
                {
                    strengths.Add("Rolling Update 배포 전략 설정됨");
                    break;
                }

                // Health Check 체크
                if (content.Contains("livenessProbe") && content.Contains("readinessProbe"))
                {
                    strengths.Add("Kubernetes Health Probe 설정됨");
                }
            }
        }
    }

    private void AnalyzeDatabaseMigrations(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var migrationsDir = Path.Combine(context.ProjectPath, "Migrations");
        var dbMigrationsDir = Path.Combine(context.ProjectPath, "migrations");

        if (Directory.Exists(migrationsDir) || Directory.Exists(dbMigrationsDir))
        {
            strengths.Add("데이터베이스 마이그레이션 버전 관리됨");
        }

        // EF Core 마이그레이션 체크
        if (context.Metadata.Dependencies.Any(d => d.Name.Contains("EntityFramework")))
        {
            if (!Directory.Exists(migrationsDir))
            {
                issues.Add(CreateIssue(
                    "EF Core 마이그레이션 없음",
                    "Entity Framework를 사용하지만 마이그레이션이 없습니다.",
                    IssueSeverity.Minor,
                    IssueCategory.DevOps,
                    suggestedFix: "dotnet ef migrations add Initial을 실행하세요."
                ));
            }
        }
    }

    private void AnalyzeSecretsInjection(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        // 빌드 타임 시크릿 주입 vs 런타임 주입 체크
        var dockerfile = Path.Combine(context.ProjectPath, "Dockerfile");
        if (File.Exists(dockerfile))
        {
            var content = File.ReadAllText(dockerfile);

            // ARG로 시크릿 전달 (위험)
            if (Regex.IsMatch(content, @"ARG\s+(API_KEY|SECRET|PASSWORD|TOKEN)", RegexOptions.IgnoreCase))
            {
                issues.Add(CreateIssue(
                    "Docker ARG로 시크릿 전달",
                    "ARG는 이미지 히스토리에 남습니다. 런타임 환경변수를 사용하세요.",
                    IssueSeverity.Major,
                    IssueCategory.DevOps,
                    filePath: "Dockerfile",
                    suggestedFix: "ENV 또는 런타임 --env 플래그를 사용하세요."
                ));
            }
        }
    }

    private void AnalyzeAutoScaling(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var k8sDir = Path.Combine(context.ProjectPath, "k8s");
        if (Directory.Exists(k8sDir))
        {
            var files = Directory.GetFiles(k8sDir, "*.yaml", SearchOption.AllDirectories);
            var hasHpa = files.Any(f =>
                File.ReadAllText(f).Contains("HorizontalPodAutoscaler"));

            if (hasHpa)
            {
                strengths.Add("Kubernetes HPA 자동 스케일링 설정됨");
            }
        }
    }

    private static string GenerateGitHubActionsTemplate()
    {
        return """
            # .github/workflows/ci.yml
            name: CI/CD Pipeline

            on:
              push:
                branches: [main, develop]
              pull_request:
                branches: [main]

            jobs:
              build-and-test:
                runs-on: ubuntu-latest
                timeout-minutes: 30

                steps:
                  - uses: actions/checkout@v4

                  - name: Setup .NET
                    uses: actions/setup-dotnet@v4
                    with:
                      dotnet-version: '8.0.x'

                  - name: Cache NuGet packages
                    uses: actions/cache@v3
                    with:
                      path: ~/.nuget/packages
                      key: nuget-${{ hashFiles('**/*.csproj') }}

                  - name: Restore dependencies
                    run: dotnet restore

                  - name: Build
                    run: dotnet build --no-restore

                  - name: Test
                    run: dotnet test --no-build --verbosity normal --collect:"XPlat Code Coverage"

                  - name: Security Scan
                    run: dotnet list package --vulnerable --include-transitive
            """;
    }

    private static string GenerateDockerfileTemplate(ProjectType projectType)
    {
        if (projectType == ProjectType.DotNetWeb || projectType == ProjectType.DotNetConsole)
        {
            return """
                # Build stage
                FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
                WORKDIR /src
                COPY ["*.csproj", "./"]
                RUN dotnet restore
                COPY . .
                RUN dotnet build -c Release -o /app/build
                RUN dotnet publish -c Release -o /app/publish

                # Runtime stage
                FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
                WORKDIR /app

                # Create non-root user
                RUN adduser --disabled-password --gecos '' appuser
                USER appuser

                COPY --from=build /app/publish .
                EXPOSE 8080
                ENTRYPOINT ["dotnet", "YourApp.dll"]
                """;
        }

        return """
            # Build stage
            FROM node:20-alpine AS build
            WORKDIR /app
            COPY package*.json ./
            RUN npm ci
            COPY . .
            RUN npm run build

            # Runtime stage
            FROM node:20-alpine
            WORKDIR /app

            # Create non-root user
            RUN adduser -D appuser
            USER appuser

            COPY --from=build /app/dist ./dist
            COPY --from=build /app/node_modules ./node_modules
            EXPOSE 3000
            CMD ["node", "dist/index.js"]
            """;
    }
}
