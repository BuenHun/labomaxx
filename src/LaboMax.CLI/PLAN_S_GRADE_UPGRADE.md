# LaboMax CLI S-Grade 업그레이드 계획

## 현재 상태 분석

### 현재 등급: C+
- Critical 이슈: 1개 (하드코딩된 Secret)
- Major 이슈: 3개
- Minor 이슈: 31개

### 주요 문제점
1. **아키텍처**: DI 없음, 하드코딩된 의존성
2. **에러 처리**: 빈 catch 블록, 예외 삼킴
3. **Phase 구현**: Phase 6-12가 하나로 통합됨
4. **테스트**: CLI 테스트 없음
5. **성능**: 순차 분석, 캐싱 없음
6. **LLM**: 통합되지 않음

---

## S급 달성 목표

| 항목 | 현재 | 목표 |
|------|------|------|
| Overall Grade | C+ | S+ |
| Critical Issues | 1 | 0 |
| Major Issues | 3 | 0 |
| 코드 커버리지 | 0% | 80%+ |
| Phase 구현 | 6개 | 12개 |
| LLM 통합 | 없음 | 완전 통합 |

---

## 구현 계획

### Phase 1: 아키텍처 리팩토링 (핵심)

#### 1.1 DI 컨테이너 도입
```csharp
// ServiceCollectionExtensions.cs
public static IServiceCollection AddLaboMaxCli(this IServiceCollection services)
{
    // Core Services
    services.AddSingleton<IAnalyzerRegistry, AnalyzerRegistry>();
    services.AddScoped<IProjectAnalysisService, ProjectAnalysisService>();
    services.AddScoped<ILlmService, LlmService>();

    // Analyzers (자동 등록)
    services.Scan(scan => scan
        .FromAssemblyOf<IPhaseAnalyzer>()
        .AddClasses(classes => classes.AssignableTo<IPhaseAnalyzer>())
        .AsImplementedInterfaces()
        .WithScopedLifetime());

    // Output Generators
    services.AddScoped<IReportGenerator, ConsoleReportGenerator>();
    services.AddScoped<IReportGenerator, MarkdownReportGenerator>();
    services.AddScoped<IReportGenerator, WordReportGenerator>();

    return services;
}
```

#### 1.2 Result<T> 패턴 도입
```csharp
// Result.cs - LaboMax.Shared에서 가져오기
public readonly struct Result<T>
{
    public bool IsSuccess { get; }
    public bool IsFailure => !IsSuccess;
    public T Value { get; }
    public Error Error { get; }

    // 암시적 변환
    public static implicit operator Result<T>(T value) => Success(value);
    public static implicit operator Result<T>(Error error) => Failure(error);
}
```

#### 1.3 에러 타입 계층
```csharp
public abstract record AnalysisError(string Code, string Message)
{
    public record ProjectNotFound(string Path)
        : AnalysisError("PROJECT_NOT_FOUND", $"프로젝트를 찾을 수 없습니다: {Path}");

    public record AnalysisFailed(string Phase, Exception Inner)
        : AnalysisError("ANALYSIS_FAILED", $"분석 실패: {Phase}");

    public record LlmUnavailable()
        : AnalysisError("LLM_UNAVAILABLE", "LLM 서비스에 연결할 수 없습니다");
}
```

#### 1.4 구조화된 로깅
```csharp
// Serilog 통합
Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Debug()
    .Enrich.WithProperty("Application", "LaboMax.CLI")
    .WriteTo.Console(new CompactJsonFormatter())
    .WriteTo.File("logs/labomax-.log", rollingInterval: RollingInterval.Day)
    .CreateLogger();
```

---

### Phase 2: 12-Phase 완전 구현

#### 2.1 Phase 6: DevOps & Infrastructure
```csharp
public sealed class Phase06_DevOpsAnalyzer : PhaseAnalyzerBase
{
    // CI/CD 파이프라인 분석
    // - GitHub Actions, GitLab CI, Azure Pipelines
    // - 빌드 시간, 테스트 커버리지 게이트
    // - 자동 롤백 설정

    // 컨테이너 전략
    // - Dockerfile 베스트 프랙티스
    // - multi-stage 빌드
    // - non-root 사용자
    // - 이미지 크기 최적화

    // IaC (Infrastructure as Code)
    // - Terraform/Pulumi 설정
    // - 환경 일관성
}
```

#### 2.2 Phase 7: Developer Experience
```csharp
public sealed class Phase07_DeveloperExperienceAnalyzer : PhaseAnalyzerBase
{
    // 문서화 품질
    // - README (badges, quick start, architecture)
    // - API docs
    // - ADRs (Architecture Decision Records)

    // 로컬 개발 환경
    // - One-command setup
    // - Hot reload
    // - Seed data

    // 온보딩 경로
    // - CONTRIBUTING.md
    // - PR/Issue 템플릿
}
```

#### 2.3 Phase 8: API Design
```csharp
public sealed class Phase08_ApiDesignAnalyzer : PhaseAnalyzerBase
{
    // RESTful 설계 품질
    // - 리소스 명명, HTTP 메서드
    // - 상태 코드 사용

    // Request/Response 설계
    // - 일관된 envelope
    // - Pagination (cursor-based)

    // 버저닝 전략
    // - URL vs Header
    // - Deprecation 정책

    // Rate Limiting
    // - 429 + Retry-After
}
```

#### 2.4 Phase 9: Data Architecture
```csharp
public sealed class Phase09_DataArchitectureAnalyzer : PhaseAnalyzerBase
{
    // 스키마 설계
    // - 정규화 수준
    // - 인덱싱 전략

    // 마이그레이션 전략
    // - 버전 관리
    // - 무중단 마이그레이션

    // 백업 & 복구
    // - RPO/RTO 정의
}
```

#### 2.5 Phase 10: Frontend Architecture
```csharp
public sealed class Phase10_FrontendAnalyzer : PhaseAnalyzerBase
{
    // 컴포넌트 아키텍처
    // - Atomic Design
    // - State management

    // 렌더링 전략
    // - SSR/SSG/ISR/CSR

    // Core Web Vitals
    // - LCP < 2.5s
    // - FID < 100ms
    // - CLS < 0.1

    // 접근성 (a11y)
    // - WCAG 2.1 AA
}
```

#### 2.6 Phase 11: AI/ML Integration
```csharp
public sealed class Phase11_AiMlAnalyzer : PhaseAnalyzerBase
{
    // 모델 통합 패턴
    // - API vs Embedded
    // - Fallback 전략

    // Prompt Engineering
    // - 버저닝
    // - Injection 방지

    // 비용 관리
    // - 토큰 추적
    // - 예산 알림

    // RAG 아키텍처
    // - Embedding 전략
    // - 청킹 전략
}
```

#### 2.7 Phase 12: CTO Strategic Assessment
```csharp
public sealed class Phase12_StrategicAnalyzer : PhaseAnalyzerBase
{
    // 기술 부채 인벤토리
    // - 의도적 vs 우발적
    // - 우선순위화

    // Build vs Buy 분석
    // - TCO 비교

    // 운영 비용
    // - 요청당 비용
    // - 스케일 예측

    // 규정 준수
    // - SOC2, GDPR 준비
}
```

---

### Phase 3: Roslyn 기반 심층 분석

#### 3.1 Roslyn Workspace 통합
```csharp
public sealed class RoslynAnalysisService
{
    public async Task<IReadOnlyList<CodeIssue>> AnalyzeProjectAsync(string projectPath)
    {
        MSBuildLocator.RegisterDefaults();

        using var workspace = MSBuildWorkspace.Create();
        var solution = await workspace.OpenSolutionAsync(solutionPath);

        var issues = new List<CodeIssue>();

        foreach (var project in solution.Projects)
        {
            var compilation = await project.GetCompilationAsync();

            // 시맨틱 분석
            issues.AddRange(await AnalyzeSemanticsAsync(compilation));

            // 메트릭 계산
            var metrics = await CalculateMetricsAsync(compilation);
        }

        return issues;
    }
}
```

#### 3.2 코드 메트릭 계산
```csharp
public sealed record CodeMetrics
{
    public int CyclomaticComplexity { get; init; }
    public int DepthOfInheritance { get; init; }
    public int ClassCoupling { get; init; }
    public int LinesOfCode { get; init; }
    public int MaintainabilityIndex { get; init; }
}
```

---

### Phase 4: LLM 통합 강화

#### 4.1 Phase별 프롬프트 템플릿
```csharp
public static class PromptTemplates
{
    public static string SecurityReview => """
        당신은 시니어 보안 엔지니어입니다. 다음 코드의 보안 취약점을 분석하세요.

        ## 분석 관점
        1. OWASP Top 10 취약점
        2. 인증/인가 문제
        3. 입력 검증 누락
        4. 시크릿 노출

        ## 코드
        ```
        {code}
        ```

        ## 출력 형식
        JSON 형식으로 응답하세요:
        {
          "issues": [
            {
              "title": "이슈 제목",
              "severity": "critical|major|minor",
              "location": "파일:라인",
              "description": "설명",
              "fix": "수정 방법",
              "fixCode": "수정된 코드"
            }
          ]
        }
        """;
}
```

#### 4.2 스트리밍 분석
```csharp
public async IAsyncEnumerable<AnalysisProgress> AnalyzeWithLlmAsync(
    AnalysisContext context,
    [EnumeratorCancellation] CancellationToken ct)
{
    foreach (var phase in _analyzers)
    {
        yield return new AnalysisProgress(phase.PhaseName, ProgressState.Started);

        // LLM 스트리밍 분석
        await foreach (var chunk in _llmService.StreamAnalysisAsync(phase, context, ct))
        {
            yield return new AnalysisProgress(phase.PhaseName, ProgressState.InProgress, chunk);
        }

        yield return new AnalysisProgress(phase.PhaseName, ProgressState.Completed);
    }
}
```

---

### Phase 5: Auto-Fix 기능

#### 5.1 수정 적용 엔진
```csharp
public sealed class AutoFixEngine
{
    public async Task<Result<int>> ApplyFixesAsync(
        IReadOnlyList<Issue> issues,
        AutoFixOptions options)
    {
        var appliedCount = 0;

        foreach (var issue in issues.Where(i => i.FixCode != null))
        {
            if (options.DryRun)
            {
                _logger.Info("Would apply fix: {Title}", issue.Title);
                continue;
            }

            var result = await ApplySingleFixAsync(issue);
            if (result.IsSuccess)
            {
                appliedCount++;
            }
        }

        return appliedCount;
    }
}
```

#### 5.2 생성 가능한 항목
- `.env.example` - 환경변수 템플릿
- `Dockerfile` - 베스트 프랙티스 적용
- `.github/workflows/ci.yml` - CI/CD 파이프라인
- `CONTRIBUTING.md` - 기여 가이드
- 누락된 테스트 스텁
- EditorConfig

---

### Phase 6: 병렬 실행 & 성능 최적화

#### 6.1 병렬 Phase 실행
```csharp
public async Task<AnalysisResult> AnalyzeParallelAsync(
    AnalysisContext context,
    CancellationToken ct)
{
    // 독립적인 Phase는 병렬 실행
    var independentPhases = new[] { 1, 2, 3, 4, 5 };
    var dependentPhases = new[] { 6, 7, 8, 9, 10, 11, 12 };

    // 1단계: 독립 Phase 병렬 실행
    var independentTasks = independentPhases
        .Select(p => _analyzers[p].AnalyzeAsync(context, ct))
        .ToList();

    var independentResults = await Task.WhenAll(independentTasks);

    // 2단계: 의존성 있는 Phase 순차 실행
    var dependentResults = new List<PhaseResult>();
    foreach (var phase in dependentPhases)
    {
        var result = await _analyzers[phase].AnalyzeAsync(context, ct);
        dependentResults.Add(result);
    }

    return CombineResults(independentResults, dependentResults);
}
```

#### 6.2 파일 캐싱
```csharp
public sealed class FileContentCache
{
    private readonly MemoryCache _cache;

    public async Task<string> GetOrLoadAsync(string filePath)
    {
        return await _cache.GetOrCreateAsync(filePath, async entry =>
        {
            entry.SetSlidingExpiration(TimeSpan.FromMinutes(5));
            return await File.ReadAllTextAsync(filePath);
        });
    }
}
```

---

### Phase 7: 테스트 인프라

#### 7.1 Analyzer 단위 테스트
```csharp
public class Phase04_SecurityAnalyzerTests
{
    [Fact]
    public async Task Should_Detect_SQL_Injection()
    {
        // Arrange
        var analyzer = new Phase04_SecurityAnalyzer();
        var context = CreateContext("""
            var query = "SELECT * FROM Users WHERE Id = " + userId;
            """);

        // Act
        var result = await analyzer.AnalyzeAsync(context);

        // Assert
        result.Issues.Should().Contain(i =>
            i.Title.Contains("SQL Injection") &&
            i.Severity == IssueSeverity.Critical);
    }
}
```

#### 7.2 CLI 통합 테스트
```csharp
public class CliIntegrationTests
{
    [Fact]
    public async Task Review_Command_Should_Output_Report()
    {
        // Arrange
        var app = new CommandApp();
        ConfigureApp(app);

        // Act
        var result = await app.RunAsync(new[] { "review", ".", "--quick" });

        // Assert
        result.Should().BeGreaterThanOrEqualTo(0);
    }
}
```

---

## 파일 구조 (최종)

```
src/LaboMax.CLI/
├── Program.cs
├── ServiceCollectionExtensions.cs          # NEW: DI 설정
├── Commands/
│   ├── ReviewCommand.cs
│   ├── QaCommand.cs
│   ├── AuditCommand.cs
│   └── DocsCommand.cs
├── Analyzers/
│   ├── IPhaseAnalyzer.cs
│   ├── PhaseAnalyzerBase.cs
│   ├── AnalyzerRegistry.cs
│   ├── Phase01_StructuralAnalyzer.cs
│   ├── Phase02_CodeQualityAnalyzer.cs
│   ├── Phase03_PerformanceAnalyzer.cs
│   ├── Phase04_SecurityAnalyzer.cs
│   ├── Phase05_TestingAnalyzer.cs
│   ├── Phase06_DevOpsAnalyzer.cs           # NEW
│   ├── Phase07_DeveloperExperienceAnalyzer.cs  # NEW
│   ├── Phase08_ApiDesignAnalyzer.cs        # NEW
│   ├── Phase09_DataArchitectureAnalyzer.cs # NEW
│   ├── Phase10_FrontendAnalyzer.cs         # NEW
│   ├── Phase11_AiMlAnalyzer.cs             # NEW
│   └── Phase12_StrategicAnalyzer.cs        # NEW
├── Services/
│   ├── IProjectAnalysisService.cs          # NEW: 인터페이스
│   ├── ProjectAnalysisService.cs
│   ├── ILlmService.cs                      # NEW: 인터페이스
│   ├── LlmService.cs
│   ├── RoslynAnalysisService.cs            # NEW: Roslyn 통합
│   └── AutoFixEngine.cs                    # NEW: 자동 수정
├── Models/
│   ├── AnalysisResult.cs
│   ├── AnalysisContext.cs
│   └── Errors.cs                           # NEW: 에러 타입
├── Output/
│   ├── IReportGenerator.cs                 # NEW: 인터페이스
│   ├── ConsoleOutput.cs
│   ├── MarkdownOutput.cs
│   └── WordDocumentGenerator.cs
├── Prompts/
│   ├── SecurityReview.md                   # NEW: LLM 프롬프트
│   ├── CodeQuality.md
│   └── Architecture.md
└── appsettings.json
```

---

## 구현 순서

### Week 1: 핵심 아키텍처
1. [ ] DI 컨테이너 통합
2. [ ] Result<T> 패턴 적용
3. [ ] 에러 타입 계층 생성
4. [ ] 구조화된 로깅 추가

### Week 2: 12-Phase 완성
1. [ ] Phase 06: DevOps Analyzer
2. [ ] Phase 07: Developer Experience Analyzer
3. [ ] Phase 08: API Design Analyzer
4. [ ] Phase 09: Data Architecture Analyzer
5. [ ] Phase 10: Frontend Analyzer
6. [ ] Phase 11: AI/ML Analyzer
7. [ ] Phase 12: Strategic Analyzer

### Week 3: 고급 기능
1. [ ] Roslyn 기반 심층 분석
2. [ ] LLM 스트리밍 통합
3. [ ] Auto-Fix 엔진
4. [ ] 병렬 실행

### Week 4: 품질 보증
1. [ ] 단위 테스트 (80%+ 커버리지)
2. [ ] 통합 테스트
3. [ ] 성능 최적화
4. [ ] 문서화 완성

---

## 예상 결과

### Before (현재)
```
Overall Grade: C+
Production Ready: NOT READY
Critical: 1, Major: 3, Minor: 31
```

### After (목표)
```
Overall Grade: S+
Production Ready: READY
Critical: 0, Major: 0, Minor: < 5
```

---

## 실행 명령

```powershell
# S급 업그레이드 적용 후
labomax review . --full

# 기대 출력
# Overall Grade: S+
# Production Readiness: READY
# 12 Phases analyzed, 0 critical issues
```
