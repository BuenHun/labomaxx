namespace LaboMax.CLI.Models;

/// <summary>
/// 전체 분석 결과
/// </summary>
public sealed record AnalysisResult
{
    public required string ProjectName { get; init; }
    public required string ProjectPath { get; init; }
    public required DateTime AnalyzedAt { get; init; }
    public required TimeSpan Duration { get; init; }
    public required IReadOnlyList<PhaseResult> Phases { get; init; }
    public required OverallGrade OverallGrade { get; init; }
    public required ProductionReadiness ProductionReadiness { get; init; }
    public required TechDebtLevel TechDebtLevel { get; init; }
    public required int TotalFiles { get; init; }
    public required int TotalLines { get; init; }
    public required IReadOnlyList<PriorityAction> TopPriorityActions { get; init; }

    public int CriticalCount => Phases.Sum(p => p.CriticalCount);
    public int MajorCount => Phases.Sum(p => p.MajorCount);
    public int MinorCount => Phases.Sum(p => p.MinorCount);
    public int QuickWinCount => Phases.Sum(p => p.QuickWinCount);
}

/// <summary>
/// 각 Phase의 분석 결과
/// </summary>
public sealed record PhaseResult
{
    public required int PhaseNumber { get; init; }
    public required string PhaseName { get; init; }
    public required Grade Grade { get; init; }
    public required IReadOnlyList<Issue> Issues { get; init; }
    public required IReadOnlyList<string> Strengths { get; init; }
    public required TimeSpan Duration { get; init; }

    public int CriticalCount => Issues.Count(i => i.Severity == IssueSeverity.Critical);
    public int MajorCount => Issues.Count(i => i.Severity == IssueSeverity.Major);
    public int MinorCount => Issues.Count(i => i.Severity == IssueSeverity.Minor);
    public int QuickWinCount => Issues.Count(i => i.IsQuickWin);
}

/// <summary>
/// 발견된 이슈
/// </summary>
public sealed record Issue
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Description { get; init; }
    public required IssueSeverity Severity { get; init; }
    public required IssueCategory Category { get; init; }
    public required string FilePath { get; init; }
    public required int? LineNumber { get; init; }
    public required string? CodeSnippet { get; init; }
    public required string? SuggestedFix { get; init; }
    public required bool IsQuickWin { get; init; }
    public required string? FixCode { get; init; }
}

/// <summary>
/// 우선순위 액션
/// </summary>
public sealed record PriorityAction
{
    public required int Priority { get; init; }
    public required string Action { get; init; }
    public required string Impact { get; init; }
    public required string Effort { get; init; }
}

/// <summary>
/// 이슈 심각도
/// </summary>
public enum IssueSeverity
{
    Critical,   // 즉시 수정 필요 (보안, 데이터 손실 위험)
    Major,      // 다음 스프린트에 수정
    Minor,      // Nice-to-have
    Info        // 정보성
}

/// <summary>
/// 이슈 카테고리
/// </summary>
public enum IssueCategory
{
    Architecture,
    CodeQuality,
    Performance,
    Security,
    Testing,
    DevOps,
    DeveloperExperience,
    ApiDesign,
    DataArchitecture,
    Frontend,
    AiMl,
    Strategy
}

/// <summary>
/// 등급 (A+ ~ F)
/// </summary>
public enum Grade
{
    APlus,   // 95-100
    A,       // 90-94
    AMinus,  // 85-89
    BPlus,   // 80-84
    B,       // 75-79
    BMinus,  // 70-74
    CPlus,   // 65-69
    C,       // 60-64
    CMinus,  // 55-59
    DPlus,   // 50-54
    D,       // 45-49
    F        // 0-44
}

/// <summary>
/// 종합 등급
/// </summary>
public enum OverallGrade
{
    SPlus,   // S+ (최상)
    S,       // S
    APlus,   // A+
    A,       // A
    AMinus,  // A-
    BPlus,   // B+
    B,       // B
    BMinus,  // B-
    CPlus,   // C+
    C,       // C
    CMinus,  // C-
    D,       // D
    F        // F (실패)
}

/// <summary>
/// 프로덕션 준비 상태
/// </summary>
public enum ProductionReadiness
{
    Ready,          // 즉시 배포 가능
    NeedsWork,      // 일부 수정 후 배포 가능
    NotReady        // 배포 불가
}

/// <summary>
/// 기술 부채 수준
/// </summary>
public enum TechDebtLevel
{
    Low,
    Medium,
    High,
    Critical
}

/// <summary>
/// Grade 확장 메서드
/// </summary>
public static class GradeExtensions
{
    public static string ToDisplayString(this Grade grade) => grade switch
    {
        Grade.APlus => "A+",
        Grade.A => "A",
        Grade.AMinus => "A-",
        Grade.BPlus => "B+",
        Grade.B => "B",
        Grade.BMinus => "B-",
        Grade.CPlus => "C+",
        Grade.C => "C",
        Grade.CMinus => "C-",
        Grade.DPlus => "D+",
        Grade.D => "D",
        Grade.F => "F",
        _ => "?"
    };

    public static string ToDisplayString(this OverallGrade grade) => grade switch
    {
        OverallGrade.SPlus => "S+",
        OverallGrade.S => "S",
        OverallGrade.APlus => "A+",
        OverallGrade.A => "A",
        OverallGrade.AMinus => "A-",
        OverallGrade.BPlus => "B+",
        OverallGrade.B => "B",
        OverallGrade.BMinus => "B-",
        OverallGrade.CPlus => "C+",
        OverallGrade.C => "C",
        OverallGrade.CMinus => "C-",
        OverallGrade.D => "D",
        OverallGrade.F => "F",
        _ => "?"
    };

    public static int ToScore(this Grade grade) => grade switch
    {
        Grade.APlus => 97,
        Grade.A => 92,
        Grade.AMinus => 87,
        Grade.BPlus => 82,
        Grade.B => 77,
        Grade.BMinus => 72,
        Grade.CPlus => 67,
        Grade.C => 62,
        Grade.CMinus => 57,
        Grade.DPlus => 52,
        Grade.D => 47,
        Grade.F => 30,
        _ => 0
    };

    public static Grade FromScore(int score) => score switch
    {
        >= 95 => Grade.APlus,
        >= 90 => Grade.A,
        >= 85 => Grade.AMinus,
        >= 80 => Grade.BPlus,
        >= 75 => Grade.B,
        >= 70 => Grade.BMinus,
        >= 65 => Grade.CPlus,
        >= 60 => Grade.C,
        >= 55 => Grade.CMinus,
        >= 50 => Grade.DPlus,
        >= 45 => Grade.D,
        _ => Grade.F
    };

    public static OverallGrade CalculateOverall(IEnumerable<Grade> grades)
    {
        var gradeList = grades.ToList();
        if (gradeList.Count == 0) return OverallGrade.F;

        var avgScore = gradeList.Average(g => g.ToScore());
        var minGrade = gradeList.Min();

        // 최저 등급이 C- 이하면 전체 등급 제한
        if (minGrade >= Grade.CMinus) avgScore = Math.Min(avgScore, 59);
        if (minGrade >= Grade.D) avgScore = Math.Min(avgScore, 49);

        return avgScore switch
        {
            >= 98 => OverallGrade.SPlus,
            >= 95 => OverallGrade.S,
            >= 92 => OverallGrade.APlus,
            >= 88 => OverallGrade.A,
            >= 85 => OverallGrade.AMinus,
            >= 82 => OverallGrade.BPlus,
            >= 78 => OverallGrade.B,
            >= 75 => OverallGrade.BMinus,
            >= 70 => OverallGrade.CPlus,
            >= 65 => OverallGrade.C,
            >= 60 => OverallGrade.CMinus,
            >= 50 => OverallGrade.D,
            _ => OverallGrade.F
        };
    }
}
