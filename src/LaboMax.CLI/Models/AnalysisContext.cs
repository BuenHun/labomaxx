using Microsoft.CodeAnalysis;

namespace LaboMax.CLI.Models;

/// <summary>
/// 분석 컨텍스트 - 분석에 필요한 모든 정보를 담음
/// </summary>
public sealed class AnalysisContext
{
    public required string ProjectPath { get; init; }
    public required string ProjectName { get; init; }
    public required IReadOnlyList<SourceFile> SourceFiles { get; init; }
    public required IReadOnlyList<string> TestFiles { get; init; }
    public required IReadOnlyList<string> ConfigFiles { get; init; }
    public required ProjectMetadata Metadata { get; init; }
    public Solution? RoslynSolution { get; set; }
    public CancellationToken CancellationToken { get; init; }
}

/// <summary>
/// 소스 파일 정보
/// </summary>
public sealed record SourceFile
{
    public required string Path { get; init; }
    public required string RelativePath { get; init; }
    public required string Content { get; init; }
    public required string Extension { get; init; }
    public required int LineCount { get; init; }
    public required long SizeBytes { get; init; }
    public SyntaxTree? SyntaxTree { get; set; }
    public SemanticModel? SemanticModel { get; set; }
}

/// <summary>
/// 프로젝트 메타데이터
/// </summary>
public sealed record ProjectMetadata
{
    public required string? SolutionFile { get; init; }
    public required IReadOnlyList<string> ProjectFiles { get; init; }
    public required ProjectType ProjectType { get; init; }
    public required IReadOnlyList<string> Frameworks { get; init; }
    public required IReadOnlyList<PackageReference> Dependencies { get; init; }
    public required bool HasTests { get; init; }
    public required bool HasCi { get; init; }
    public required bool HasDocker { get; init; }
    public required bool HasReadme { get; init; }
}

/// <summary>
/// 패키지 참조
/// </summary>
public sealed record PackageReference
{
    public required string Name { get; init; }
    public required string? Version { get; init; }
}

/// <summary>
/// 프로젝트 타입
/// </summary>
public enum ProjectType
{
    Unknown,
    DotNetConsole,
    DotNetWeb,
    DotNetLibrary,
    DotNetWinUI,
    NodeJs,
    Python,
    Go,
    Rust,
    Java,
    Mixed
}

/// <summary>
/// 분석 옵션
/// </summary>
public sealed record AnalysisOptions
{
    public AnalysisMode Mode { get; init; } = AnalysisMode.Full;
    public bool EnableLlm { get; init; } = true;
    public bool GenerateFixes { get; init; } = false;
    public bool GenerateTests { get; init; } = false;
    public OutputFormat OutputFormat { get; init; } = OutputFormat.Console;
    public string? OutputPath { get; init; }
    public IReadOnlyList<int>? SpecificPhases { get; init; }
    public bool Verbose { get; init; } = false;
}

/// <summary>
/// 분석 모드
/// </summary>
public enum AnalysisMode
{
    Full,           // 12단계 전체
    Quick,          // Phase 1, 2, 4, 5
    Security,       // Phase 4 집중
    Performance,    // Phase 3 집중
    Architecture,   // Phase 1, 8, 9, 12
    PreLaunch       // Phase 4, 5, 6, 9, 12
}

/// <summary>
/// 출력 형식
/// </summary>
public enum OutputFormat
{
    Console,
    Markdown,
    Json,
    Html,
    Word
}

/// <summary>
/// QA 분석 옵션
/// </summary>
public sealed record QaOptions
{
    public QaMode Mode { get; init; } = QaMode.Full;
    public bool GenerateTests { get; init; } = false;
    public bool AutoFix { get; init; } = false;
    public bool RunTests { get; init; } = true;
    public int MaxIterations { get; init; } = 10;
}

/// <summary>
/// QA 모드
/// </summary>
public enum QaMode
{
    Full,           // 12단계 전체
    Quick,          // Phase 1, 2, 3, 6
    Unit,           // Phase 2 집중
    Integration,    // Phase 3 집중
    Security,       // Phase 5 집중
    Chaos,          // Phase 7 집중
    EdgeCase,       // Phase 8 집중
    Performance,    // Phase 9 집중
    DataIntegrity,  // Phase 10 집중
    PreLaunch       // Phase 5, 6, 7, 9, 12
}

/// <summary>
/// 설계서 평가 결과
/// </summary>
public sealed record DesignEvaluationResult
{
    public required string DocumentName { get; init; }
    public required DateTime EvaluatedAt { get; init; }
    public required DesignMetadata Metadata { get; init; }
    public required int TotalScore { get; init; }
    public required DesignGrade Grade { get; init; }
    public required ArchitectureScore ArchitectureScore { get; init; }
    public required ProgrammingScore ProgrammingScore { get; init; }
    public required BusinessScore BusinessScore { get; init; }
    public required UxScore UxScore { get; init; }
    public required IReadOnlyList<EvaluatorFeedback> EvaluatorFeedbacks { get; init; }
    public required IReadOnlyList<ImprovementItem> ImprovementRoadmap { get; init; }
}

/// <summary>
/// 설계서 메타데이터
/// </summary>
public sealed record DesignMetadata
{
    public required string ProjectType { get; init; }
    public required string Scale { get; init; }
    public required string Domain { get; init; }
    public required IReadOnlyList<string> TechStack { get; init; }
}

/// <summary>
/// 설계서 등급
/// </summary>
public enum DesignGrade
{
    S,      // 90-100
    A,      // 80-89
    B,      // 70-79
    C,      // 60-69
    D       // 0-59
}

/// <summary>
/// 아키텍처 점수 (25점 만점)
/// </summary>
public sealed record ArchitectureScore
{
    public required int SystemDesign { get; init; }         // 7점
    public required int Scalability { get; init; }          // 5점
    public required int TechStackFit { get; init; }         // 5점
    public required int SecurityArchitecture { get; init; } // 4점
    public required int Integration { get; init; }          // 4점
    public int Total => SystemDesign + Scalability + TechStackFit + SecurityArchitecture + Integration;
}

/// <summary>
/// 프로그래밍 점수 (25점 만점)
/// </summary>
public sealed record ProgrammingScore
{
    public required int ImplementationSpec { get; init; }   // 7점
    public required int CodeQualityBase { get; init; }      // 5점
    public required int PerformanceConsideration { get; init; } // 5점
    public required int ErrorHandling { get; init; }        // 4점
    public required int DeveloperExperience { get; init; }  // 4점
    public int Total => ImplementationSpec + CodeQualityBase + PerformanceConsideration + ErrorHandling + DeveloperExperience;
}

/// <summary>
/// 비즈니스 점수 (25점 만점)
/// </summary>
public sealed record BusinessScore
{
    public required int BusinessAlignment { get; init; }    // 7점
    public required int Feasibility { get; init; }          // 6점
    public required int RiskManagement { get; init; }       // 5점
    public required int TechDebt { get; init; }             // 4점
    public required int Governance { get; init; }           // 3점
    public int Total => BusinessAlignment + Feasibility + RiskManagement + TechDebt + Governance;
}

/// <summary>
/// UX 점수 (25점 만점)
/// </summary>
public sealed record UxScore
{
    public required int UserCenteredDesign { get; init; }   // 7점
    public required int InformationArchitecture { get; init; } // 6점
    public required int InteractionDesign { get; init; }    // 5점
    public required int Accessibility { get; init; }        // 4점
    public required int DesignSystem { get; init; }         // 3점
    public int Total => UserCenteredDesign + InformationArchitecture + InteractionDesign + Accessibility + DesignSystem;
}

/// <summary>
/// 평가위원 피드백
/// </summary>
public sealed record EvaluatorFeedback
{
    public required string Role { get; init; }
    public required IReadOnlyList<string> Strengths { get; init; }
    public required IReadOnlyList<FeedbackItem> Improvements { get; init; }
    public required string? ImprovementExample { get; init; }
}

/// <summary>
/// 피드백 항목
/// </summary>
public sealed record FeedbackItem
{
    public required string Description { get; init; }
    public required FeedbackSeverity Severity { get; init; }
}

/// <summary>
/// 피드백 심각도
/// </summary>
public enum FeedbackSeverity
{
    Critical,
    Major,
    Minor
}

/// <summary>
/// 개선 항목
/// </summary>
public sealed record ImprovementItem
{
    public required ImprovementPriority Priority { get; init; }
    public required string Description { get; init; }
}

/// <summary>
/// 개선 우선순위
/// </summary>
public enum ImprovementPriority
{
    Critical,   // 즉시 해결
    ShortTerm,  // 1주 내
    MidTerm,    // 2-4주
    LongTerm    // 1개월+
}
