using LaboMax.CLI.Analyzers;
using LaboMax.CLI.Infrastructure;
using LaboMax.CLI.Models;

namespace LaboMax.CLI.Services;

/// <summary>
/// 프로젝트 분석 서비스
/// </summary>
public sealed class ProjectAnalysisService : IProjectAnalysisService
{
    private readonly AnalyzerRegistry _registry;

    public ProjectAnalysisService()
    {
        _registry = new AnalyzerRegistry();
    }

    /// <summary>
    /// 프로젝트 분석 수행
    /// </summary>
    public async Task<AnalysisResult> AnalyzeAsync(
        string projectPath,
        AnalysisOptions options,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();

        progress?.Report("프로젝트 스캔 중...");

        // 분석 컨텍스트 생성
        var context = await CreateContextAsync(projectPath, ct);

        progress?.Report($"{context.SourceFiles.Count}개 소스 파일 발견");

        // 분석기 선택
        var analyzers = _registry.GetAnalyzersForMode(options.Mode);

        progress?.Report($"{analyzers.Count}개 Phase 분석 시작");

        // 각 Phase 분석 수행
        var phases = new List<PhaseResult>();

        foreach (var analyzer in analyzers)
        {
            progress?.Report($"Phase {analyzer.PhaseNumber}: {analyzer.PhaseName}");

            var result = await analyzer.AnalyzeAsync(context, ct);
            phases.Add(result);
        }

        sw.Stop();

        // 종합 등급 계산
        var overallGrade = GradeExtensions.CalculateOverall(phases.Select(p => p.Grade));
        var productionReadiness = CalculateProductionReadiness(phases);
        var techDebtLevel = CalculateTechDebtLevel(phases);
        var priorityActions = GeneratePriorityActions(phases);

        return new AnalysisResult
        {
            ProjectName = context.ProjectName,
            ProjectPath = context.ProjectPath,
            AnalyzedAt = DateTime.Now,
            Duration = sw.Elapsed,
            Phases = phases,
            OverallGrade = overallGrade,
            ProductionReadiness = productionReadiness,
            TechDebtLevel = techDebtLevel,
            TotalFiles = context.SourceFiles.Count,
            TotalLines = context.SourceFiles.Sum(f => f.LineCount),
            TopPriorityActions = priorityActions
        };
    }

    /// <summary>
    /// 분석 컨텍스트 생성
    /// </summary>
    private async Task<AnalysisContext> CreateContextAsync(string projectPath, CancellationToken ct)
    {
        var fullPath = Path.GetFullPath(projectPath);

        if (!Directory.Exists(fullPath))
        {
            throw new DirectoryNotFoundException($"프로젝트 경로를 찾을 수 없습니다: {fullPath}");
        }

        // 소스 파일 수집
        var sourceFiles = await CollectSourceFilesAsync(fullPath, ct);

        // 테스트 파일 수집
        var testFiles = Directory.Exists(fullPath)
            ? Directory.GetFiles(fullPath, "*Test*.cs", SearchOption.AllDirectories)
                .Concat(Directory.GetFiles(fullPath, "*Tests*.cs", SearchOption.AllDirectories))
                .Distinct()
                .ToList()
            : new List<string>();

        // 설정 파일 수집
        var configFiles = new List<string>();
        var configPatterns = new[] { "appsettings*.json", "*.config", ".env*", "*.yaml", "*.yml" };
        foreach (var pattern in configPatterns)
        {
            configFiles.AddRange(Directory.GetFiles(fullPath, pattern, SearchOption.AllDirectories));
        }

        // 메타데이터 수집
        var metadata = await CollectMetadataAsync(fullPath, ct);

        return new AnalysisContext
        {
            ProjectPath = fullPath,
            ProjectName = Path.GetFileName(fullPath),
            SourceFiles = sourceFiles,
            TestFiles = testFiles,
            ConfigFiles = configFiles,
            Metadata = metadata,
            CancellationToken = ct
        };
    }

    /// <summary>
    /// 소스 파일 수집
    /// </summary>
    private async Task<IReadOnlyList<SourceFile>> CollectSourceFilesAsync(string projectPath, CancellationToken ct)
    {
        var extensions = new[] { ".cs", ".ts", ".tsx", ".js", ".jsx", ".py", ".go", ".rs", ".java" };
        var excludePatterns = new[] { "bin", "obj", "node_modules", ".git", "packages", "TestResults" };

        var files = new List<SourceFile>();

        foreach (var ext in extensions)
        {
            var matches = Directory.GetFiles(projectPath, $"*{ext}", SearchOption.AllDirectories);

            foreach (var match in matches)
            {
                // 제외 패턴 확인
                if (excludePatterns.Any(p => match.Contains(Path.DirectorySeparatorChar + p + Path.DirectorySeparatorChar)))
                {
                    continue;
                }

                try
                {
                    var content = await File.ReadAllTextAsync(match, ct);
                    var relativePath = Path.GetRelativePath(projectPath, match);

                    files.Add(new SourceFile
                    {
                        Path = match,
                        RelativePath = relativePath,
                        Content = content,
                        Extension = ext,
                        LineCount = content.Split('\n').Length,
                        SizeBytes = new FileInfo(match).Length
                    });
                }
                catch
                {
                    // 읽기 실패한 파일은 건너뜀
                }
            }
        }

        return files;
    }

    /// <summary>
    /// 프로젝트 메타데이터 수집
    /// </summary>
    private async Task<ProjectMetadata> CollectMetadataAsync(string projectPath, CancellationToken ct)
    {
        // 솔루션 파일 찾기
        var slnFiles = Directory.GetFiles(projectPath, "*.sln", SearchOption.TopDirectoryOnly);
        var solutionFile = slnFiles.FirstOrDefault();

        // 프로젝트 파일 찾기
        var projectFiles = new List<string>();
        projectFiles.AddRange(Directory.GetFiles(projectPath, "*.csproj", SearchOption.AllDirectories));
        projectFiles.AddRange(Directory.GetFiles(projectPath, "package.json", SearchOption.AllDirectories));
        projectFiles.AddRange(Directory.GetFiles(projectPath, "*.fsproj", SearchOption.AllDirectories));

        // 프로젝트 타입 결정
        var projectType = DetermineProjectType(projectPath, projectFiles);

        // 의존성 수집
        var dependencies = new List<PackageReference>();
        foreach (var projFile in projectFiles.Where(p => p.EndsWith(".csproj")))
        {
            try
            {
                var content = await File.ReadAllTextAsync(projFile, ct);
                var matches = System.Text.RegularExpressions.Regex.Matches(
                    content,
                    @"<PackageReference\s+Include=""([^""]+)""(?:\s+Version=""([^""]+)"")?");

                foreach (System.Text.RegularExpressions.Match match in matches)
                {
                    dependencies.Add(new PackageReference
                    {
                        Name = match.Groups[1].Value,
                        Version = match.Groups[2].Success ? match.Groups[2].Value : null
                    });
                }
            }
            catch
            {
                // 파싱 실패 시 건너뜀
            }
        }

        // 프레임워크 추출
        var frameworks = new List<string>();
        foreach (var projFile in projectFiles.Where(p => p.EndsWith(".csproj")))
        {
            try
            {
                var content = await File.ReadAllTextAsync(projFile, ct);
                var match = System.Text.RegularExpressions.Regex.Match(
                    content,
                    @"<TargetFramework>([^<]+)</TargetFramework>");

                if (match.Success)
                {
                    frameworks.Add(match.Groups[1].Value);
                }
            }
            catch
            {
                // 파싱 실패 시 건너뜀
            }
        }

        return new ProjectMetadata
        {
            SolutionFile = solutionFile,
            ProjectFiles = projectFiles,
            ProjectType = projectType,
            Frameworks = frameworks.Distinct().ToList(),
            Dependencies = dependencies,
            HasTests = Directory.Exists(Path.Combine(projectPath, "tests")) ||
                      projectFiles.Any(p => p.Contains("Test")),
            HasCi = Directory.Exists(Path.Combine(projectPath, ".github", "workflows")) ||
                   File.Exists(Path.Combine(projectPath, ".gitlab-ci.yml")),
            HasDocker = File.Exists(Path.Combine(projectPath, "Dockerfile")),
            HasReadme = File.Exists(Path.Combine(projectPath, "README.md"))
        };
    }

    /// <summary>
    /// 프로젝트 타입 결정
    /// </summary>
    private ProjectType DetermineProjectType(string projectPath, IReadOnlyList<string> projectFiles)
    {
        // .csproj 파일 분석
        foreach (var projFile in projectFiles.Where(p => p.EndsWith(".csproj")))
        {
            try
            {
                var content = File.ReadAllText(projFile);

                if (content.Contains("Microsoft.NET.Sdk.Web"))
                    return ProjectType.DotNetWeb;

                if (content.Contains("WinUI") || content.Contains("WindowsAppSDK"))
                    return ProjectType.DotNetWinUI;

                if (content.Contains("<OutputType>Exe</OutputType>"))
                    return ProjectType.DotNetConsole;

                if (content.Contains("<OutputType>Library</OutputType>"))
                    return ProjectType.DotNetLibrary;
            }
            catch
            {
                // 파싱 실패 시 건너뜀
            }
        }

        // package.json 확인
        if (projectFiles.Any(p => p.EndsWith("package.json")))
            return ProjectType.NodeJs;

        // 다른 언어 확인
        if (Directory.GetFiles(projectPath, "*.py", SearchOption.AllDirectories).Length > 0)
            return ProjectType.Python;

        if (Directory.GetFiles(projectPath, "*.go", SearchOption.AllDirectories).Length > 0)
            return ProjectType.Go;

        return ProjectType.Unknown;
    }

    /// <summary>
    /// 프로덕션 준비 상태 계산
    /// </summary>
    private ProductionReadiness CalculateProductionReadiness(IReadOnlyList<PhaseResult> phases)
    {
        var criticalCount = phases.Sum(p => p.CriticalCount);
        var majorCount = phases.Sum(p => p.MajorCount);
        var minGrade = phases.Min(p => p.Grade);

        if (criticalCount > 0 || minGrade >= Grade.D)
            return ProductionReadiness.NotReady;

        if (majorCount > 5 || minGrade >= Grade.CMinus)
            return ProductionReadiness.NeedsWork;

        return ProductionReadiness.Ready;
    }

    /// <summary>
    /// 기술 부채 수준 계산
    /// </summary>
    private TechDebtLevel CalculateTechDebtLevel(IReadOnlyList<PhaseResult> phases)
    {
        var totalIssues = phases.Sum(p => p.Issues.Count);
        var criticalCount = phases.Sum(p => p.CriticalCount);
        var majorCount = phases.Sum(p => p.MajorCount);

        if (criticalCount > 5 || majorCount > 20)
            return TechDebtLevel.Critical;

        if (criticalCount > 2 || majorCount > 10)
            return TechDebtLevel.High;

        if (majorCount > 5 || totalIssues > 20)
            return TechDebtLevel.Medium;

        return TechDebtLevel.Low;
    }

    /// <summary>
    /// 우선순위 액션 생성
    /// </summary>
    private IReadOnlyList<PriorityAction> GeneratePriorityActions(IReadOnlyList<PhaseResult> phases)
    {
        var actions = new List<PriorityAction>();
        var priority = 1;

        // Critical 이슈 먼저
        foreach (var phase in phases)
        {
            foreach (var issue in phase.Issues.Where(i => i.Severity == IssueSeverity.Critical).Take(3))
            {
                actions.Add(new PriorityAction
                {
                    Priority = priority++,
                    Action = issue.Title,
                    Impact = "Critical - 즉시 수정 필요",
                    Effort = issue.IsQuickWin ? "Low (< 1시간)" : "Medium"
                });

                if (priority > 5) break;
            }
            if (priority > 5) break;
        }

        // Major 이슈
        if (priority <= 5)
        {
            foreach (var phase in phases)
            {
                foreach (var issue in phase.Issues.Where(i => i.Severity == IssueSeverity.Major).Take(3))
                {
                    actions.Add(new PriorityAction
                    {
                        Priority = priority++,
                        Action = issue.Title,
                        Impact = "Major - 다음 스프린트에 수정",
                        Effort = issue.IsQuickWin ? "Low" : "Medium to High"
                    });

                    if (priority > 5) break;
                }
                if (priority > 5) break;
            }
        }

        return actions.Take(5).ToList();
    }

    /// <summary>
    /// 병렬 프로젝트 분석 수행 (S-Grade: Phase 1-5 병렬, Phase 6-12 순차)
    /// </summary>
    public async Task<AnalysisResult> AnalyzeParallelAsync(
        string projectPath,
        AnalysisOptions options,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();

        progress?.Report("프로젝트 스캔 중...");

        // 분석 컨텍스트 생성
        var context = await CreateContextAsync(projectPath, ct);

        progress?.Report($"{context.SourceFiles.Count}개 소스 파일 발견");

        // 분석기 선택
        var analyzers = _registry.GetAnalyzersForMode(options.Mode);

        // Phase 그룹 분리: 독립 (1-5), 종속 (6-12)
        var (independent, dependent) = _registry.GetParallelGroups();
        var selectedIndependent = analyzers.Where(a => independent.Contains(a)).ToList();
        var selectedDependent = analyzers.Where(a => dependent.Contains(a)).ToList();

        progress?.Report($"{analyzers.Count}개 Phase 병렬 분석 시작 (독립: {selectedIndependent.Count}, 종속: {selectedDependent.Count})");

        var phases = new List<PhaseResult>();

        // Phase 1-5 병렬 실행
        if (selectedIndependent.Count > 0)
        {
            progress?.Report("Phase 1-5 병렬 실행 중...");

            var independentTasks = selectedIndependent.Select(async analyzer =>
            {
                var result = await analyzer.AnalyzeAsync(context, ct);
                return result;
            });

            var independentResults = await Task.WhenAll(independentTasks);
            phases.AddRange(independentResults.OrderBy(r => r.PhaseNumber));
        }

        // Phase 6-12 순차 실행 (이전 결과 참조 가능)
        foreach (var analyzer in selectedDependent)
        {
            progress?.Report($"Phase {analyzer.PhaseNumber}: {analyzer.PhaseName}");

            var result = await analyzer.AnalyzeAsync(context, ct);
            phases.Add(result);
        }

        sw.Stop();

        // 종합 등급 계산
        var overallGrade = GradeExtensions.CalculateOverall(phases.Select(p => p.Grade));
        var productionReadiness = CalculateProductionReadiness(phases);
        var techDebtLevel = CalculateTechDebtLevel(phases);
        var priorityActions = GeneratePriorityActions(phases);

        return new AnalysisResult
        {
            ProjectName = context.ProjectName,
            ProjectPath = context.ProjectPath,
            AnalyzedAt = DateTime.Now,
            Duration = sw.Elapsed,
            Phases = phases,
            OverallGrade = overallGrade,
            ProductionReadiness = productionReadiness,
            TechDebtLevel = techDebtLevel,
            TotalFiles = context.SourceFiles.Count,
            TotalLines = context.SourceFiles.Sum(f => f.LineCount),
            TopPriorityActions = priorityActions
        };
    }
}
