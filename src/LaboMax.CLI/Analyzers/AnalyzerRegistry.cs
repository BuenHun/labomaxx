using LaboMax.CLI.Infrastructure;

namespace LaboMax.CLI.Analyzers;

/// <summary>
/// 모든 Phase 분석기를 관리하는 레지스트리 (S-Grade: 12 Phase 완전 구현)
/// </summary>
public sealed class AnalyzerRegistry : IAnalyzerRegistry
{
    private readonly List<IPhaseAnalyzer> _analyzers;

    public AnalyzerRegistry()
    {
        // S-Grade: 12개 Phase 모두 개별 구현
        _analyzers = new List<IPhaseAnalyzer>
        {
            // Core Analysis (1-5)
            new Phase01_StructuralAnalyzer(),
            new Phase02_CodeQualityAnalyzer(),
            new Phase03_PerformanceAnalyzer(),
            new Phase04_SecurityAnalyzer(),
            new Phase05_TestingAnalyzer(),

            // Operations & Experience (6-7)
            new Phase06_DevOpsAnalyzer(),
            new Phase07_DeveloperExperienceAnalyzer(),

            // Architecture Deep Dive (8-10)
            new Phase08_ApiDesignAnalyzer(),
            new Phase09_DataArchitectureAnalyzer(),
            new Phase10_FrontendAnalyzer(),

            // Strategic (11-12)
            new Phase11_AiMlAnalyzer(),
            new Phase12_StrategicAnalyzer()
        };
    }

    public IReadOnlyList<IPhaseAnalyzer> GetAllAnalyzers() => _analyzers;

    public IReadOnlyList<IPhaseAnalyzer> GetAnalyzersForMode(Models.AnalysisMode mode)
    {
        return mode switch
        {
            // Full: 12 Phase 모두
            Models.AnalysisMode.Full => _analyzers,

            // Quick: 핵심 4 Phase (구조, 코드품질, 보안, 테스트)
            Models.AnalysisMode.Quick => _analyzers
                .Where(a => a.PhaseNumber is 1 or 2 or 4 or 5)
                .ToList(),

            // Security: 보안 집중 + 관련 Phase
            Models.AnalysisMode.Security => _analyzers
                .Where(a => a.PhaseNumber is 4 or 8 or 11)
                .ToList(),

            // Performance: 성능 + 데이터 아키텍처
            Models.AnalysisMode.Performance => _analyzers
                .Where(a => a.PhaseNumber is 3 or 9 or 10)
                .ToList(),

            // Architecture: 구조 + API + 데이터 + 전략
            Models.AnalysisMode.Architecture => _analyzers
                .Where(a => a.PhaseNumber is 1 or 8 or 9 or 12)
                .ToList(),

            // PreLaunch: 보안, 테스트, DevOps, 전략
            Models.AnalysisMode.PreLaunch => _analyzers
                .Where(a => a.PhaseNumber is 4 or 5 or 6 or 12)
                .ToList(),

            _ => _analyzers
        };
    }

    /// <summary>
    /// 병렬 실행 가능한 Phase 그룹 반환
    /// </summary>
    public (IReadOnlyList<IPhaseAnalyzer> Independent, IReadOnlyList<IPhaseAnalyzer> Dependent) GetParallelGroups()
    {
        // Phase 1-5는 독립적으로 병렬 실행 가능
        var independent = _analyzers.Where(a => a.PhaseNumber <= 5).ToList();

        // Phase 6-12는 일부 이전 결과에 의존할 수 있음
        var dependent = _analyzers.Where(a => a.PhaseNumber > 5).ToList();

        return (independent, dependent);
    }
}
