using System.Text.RegularExpressions;
using LaboMax.CLI.Models;

namespace LaboMax.CLI.Analyzers;

/// <summary>
/// Phase 9: Data Architecture (데이터 아키텍처)
/// - 스키마 설계
/// - 마이그레이션 전략
/// - 백업 & 복구
/// - 데이터 생명주기
/// - 쿼리 최적화
/// - 다중 테넌시
/// </summary>
public sealed class Phase09_DataArchitectureAnalyzer : PhaseAnalyzerBase
{
    public override int PhaseNumber => 9;
    public override string PhaseName => "Data Architecture";
    public override string Description => "데이터 스키마, 마이그레이션, 백업 분석";

    protected override async Task AnalyzeCoreAsync(
        AnalysisContext context,
        List<Issue> issues,
        List<string> strengths,
        CancellationToken ct)
    {
        await Task.Run(() =>
        {
            AnalyzeSchemaDesign(context, issues, strengths);
            AnalyzeDataModeling(context, issues, strengths);
            AnalyzeMigrationStrategy(context, issues, strengths);
            AnalyzeQueryOptimization(context, issues, strengths);
            AnalyzeDataAccessLayer(context, issues, strengths);
            AnalyzeDataValidation(context, issues, strengths);
            AnalyzeMultiTenancy(context, issues, strengths);
        }, ct);
    }

    private void AnalyzeSchemaDesign(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var hasEfCore = context.Metadata.Dependencies.Any(d =>
            d.Name.Contains("EntityFramework", StringComparison.OrdinalIgnoreCase));
        var hasDapper = context.Metadata.Dependencies.Any(d =>
            d.Name.Contains("Dapper", StringComparison.OrdinalIgnoreCase));

        if (hasEfCore)
        {
            strengths.Add("Entity Framework Core ORM 사용");
            AnalyzeEfCorePatterns(context, issues, strengths);
        }

        if (hasDapper)
        {
            strengths.Add("Dapper 마이크로 ORM 사용");
        }

        // DbContext 분석
        foreach (var file in context.SourceFiles.Where(f => f.Extension == ".cs"))
        {
            var content = file.Content;

            // Index 설정 체크
            if (content.Contains(".HasIndex(") || content.Contains("[Index("))
            {
                strengths.Add("DB 인덱스 명시적 설정");
            }

            // Soft Delete 패턴 체크
            if (content.Contains("IsDeleted") || content.Contains("DeletedAt") ||
                content.Contains("SoftDelete"))
            {
                strengths.Add("Soft Delete 패턴 사용");
            }

            // Audit 컬럼 체크
            if (content.Contains("CreatedAt") && content.Contains("UpdatedAt"))
            {
                strengths.Add("Audit 컬럼 (CreatedAt, UpdatedAt) 사용");
            }
            else if (content.Contains("DbContext") && !content.Contains("CreatedAt"))
            {
                issues.Add(CreateIssue(
                    "Audit 컬럼 누락",
                    "엔티티에 CreatedAt, UpdatedAt 컬럼이 없으면 변경 추적이 어렵습니다.",
                    IssueSeverity.Minor,
                    IssueCategory.DataArchitecture,
                    filePath: file.RelativePath,
                    suggestedFix: "BaseEntity에 CreatedAt, UpdatedAt, CreatedBy 등을 추가하세요."
                ));
                break;
            }
        }
    }

    private void AnalyzeEfCorePatterns(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        foreach (var file in context.SourceFiles.Where(f => f.Extension == ".cs"))
        {
            var content = file.Content;

            // DbContext 상속 체크
            if (!content.Contains(": DbContext"))
            {
                continue;
            }

            // SaveChanges 인터셉터 체크
            if (content.Contains("SaveChangesInterceptor") || content.Contains("OnBeforeSaveChanges"))
            {
                strengths.Add("SaveChanges 인터셉터로 공통 로직 처리");
            }

            // 글로벌 쿼리 필터 체크
            if (content.Contains("HasQueryFilter"))
            {
                strengths.Add("Global Query Filter 사용");
            }

            // Concurrency Token 체크
            if (content.Contains("[ConcurrencyCheck]") || content.Contains(".IsConcurrencyToken()") ||
                content.Contains("RowVersion"))
            {
                strengths.Add("Optimistic Concurrency 설정됨");
            }
        }
    }

    private void AnalyzeDataModeling(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        foreach (var file in context.SourceFiles.Where(f => f.Extension == ".cs"))
        {
            var content = file.Content;

            // Value Object 패턴 체크
            if (content.Contains("ValueObject") || content.Contains("record struct"))
            {
                strengths.Add("Value Object 패턴 사용");
            }

            // Domain Events 체크
            if (content.Contains("DomainEvent") || content.Contains("IDomainEvent"))
            {
                strengths.Add("Domain Events 패턴 사용");
            }

            // 무분별한 public setter 체크
            var publicSetterCount = Regex.Matches(content, @"public\s+\w+\s+\w+\s*\{\s*get;\s*set;\s*\}").Count;
            if (publicSetterCount > 20)
            {
                issues.Add(CreateIssue(
                    "과도한 public setter 사용",
                    "모든 프로퍼티가 public setter면 도메인 불변성이 깨질 수 있습니다.",
                    IssueSeverity.Minor,
                    IssueCategory.DataArchitecture,
                    filePath: file.RelativePath,
                    suggestedFix: "private set 또는 init을 사용하세요."
                ));
                break;
            }
        }
    }

    private void AnalyzeMigrationStrategy(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var migrationsDir = Path.Combine(context.ProjectPath, "Migrations");
        var srcMigrationsDir = Directory.GetDirectories(context.ProjectPath, "Migrations", SearchOption.AllDirectories);

        if (Directory.Exists(migrationsDir) || srcMigrationsDir.Length > 0)
        {
            strengths.Add("데이터베이스 마이그레이션 버전 관리됨");

            // 마이그레이션 파일 분석
            var migrationDir = Directory.Exists(migrationsDir) ? migrationsDir : srcMigrationsDir.FirstOrDefault();
            if (migrationDir != null)
            {
                var migrations = Directory.GetFiles(migrationDir, "*.cs")
                    .Where(f => !f.Contains("Designer") && !f.Contains("Snapshot"))
                    .ToList();

                if (migrations.Count > 0)
                {
                    strengths.Add($"{migrations.Count}개 마이그레이션 버전 관리 중");

                    // 최근 마이그레이션에서 데이터 손실 위험 체크
                    var recentMigration = migrations.LastOrDefault();
                    if (recentMigration != null)
                    {
                        var content = File.ReadAllText(recentMigration);

                        // 컬럼 삭제/변경 체크
                        if (content.Contains("DropColumn") || content.Contains("AlterColumn"))
                        {
                            issues.Add(CreateIssue(
                                "마이그레이션에 데이터 손실 위험",
                                "DropColumn 또는 AlterColumn은 데이터 손실을 유발할 수 있습니다.",
                                IssueSeverity.Major,
                                IssueCategory.DataArchitecture,
                                filePath: Path.GetFileName(recentMigration),
                                suggestedFix: "데이터 백업 후 마이그레이션을 실행하세요."
                            ));
                        }
                    }
                }
            }
        }
        else
        {
            var hasEfCore = context.Metadata.Dependencies.Any(d =>
                d.Name.Contains("EntityFramework"));

            if (hasEfCore)
            {
                issues.Add(CreateIssue(
                    "EF Core 마이그레이션 없음",
                    "데이터베이스 스키마가 버전 관리되지 않습니다.",
                    IssueSeverity.Minor,
                    IssueCategory.DataArchitecture,
                    suggestedFix: "dotnet ef migrations add Initial을 실행하세요."
                ));
            }
        }

        // DbUp, Flyway 등 다른 마이그레이션 도구 체크
        if (context.Metadata.Dependencies.Any(d => d.Name.Contains("DbUp")))
        {
            strengths.Add("DbUp으로 SQL 스크립트 기반 마이그레이션");
        }

        if (context.Metadata.Dependencies.Any(d => d.Name.Contains("FluentMigrator")))
        {
            strengths.Add("FluentMigrator로 마이그레이션 관리");
        }
    }

    private void AnalyzeQueryOptimization(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        foreach (var file in context.SourceFiles.Where(f => f.Extension == ".cs"))
        {
            var content = file.Content;

            // AsNoTracking 사용 체크
            if (content.Contains("AsNoTracking()"))
            {
                strengths.Add("읽기 전용 쿼리에 AsNoTracking 사용");
            }

            // Include + ThenInclude (Eager Loading)
            if (content.Contains(".Include(") && content.Contains(".ThenInclude("))
            {
                strengths.Add("Eager Loading으로 N+1 문제 해결");
            }

            // Split Query 사용
            if (content.Contains("AsSplitQuery()"))
            {
                strengths.Add("Split Query로 Cartesian Explosion 방지");
            }

            // Raw SQL 사용 체크
            if (content.Contains("FromSqlRaw") || content.Contains("ExecuteSqlRaw"))
            {
                // 파라미터화 체크
                if (Regex.IsMatch(content, @"FromSqlRaw\([^,]+\+"))
                {
                    issues.Add(CreateIssue(
                        "Raw SQL에 문자열 연결 사용",
                        "SQL Injection 위험이 있습니다. 파라미터를 사용하세요.",
                        IssueSeverity.Critical,
                        IssueCategory.DataArchitecture,
                        filePath: file.RelativePath,
                        suggestedFix: "FromSqlInterpolated 또는 파라미터 배열을 사용하세요."
                    ));
                }
            }

            // Compiled Query 사용
            if (content.Contains("EF.CompileQuery") || content.Contains("EF.CompileAsyncQuery"))
            {
                strengths.Add("Compiled Query로 쿼리 성능 최적화");
            }
        }
    }

    private void AnalyzeDataAccessLayer(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var hasRepository = false;
        var hasUnitOfWork = false;
        var hasSpecification = false;

        foreach (var file in context.SourceFiles.Where(f => f.Extension == ".cs"))
        {
            var content = file.Content;

            if (content.Contains("IRepository") || content.Contains("Repository<"))
            {
                hasRepository = true;
            }

            if (content.Contains("IUnitOfWork") || content.Contains("UnitOfWork"))
            {
                hasUnitOfWork = true;
            }

            if (content.Contains("ISpecification") || content.Contains("Specification<"))
            {
                hasSpecification = true;
            }
        }

        if (hasRepository)
        {
            strengths.Add("Repository 패턴으로 데이터 접근 추상화");
        }

        if (hasUnitOfWork)
        {
            strengths.Add("Unit of Work 패턴으로 트랜잭션 관리");
        }

        if (hasSpecification)
        {
            strengths.Add("Specification 패턴으로 쿼리 조건 재사용");
        }

        // 직접 DbContext 의존성 체크
        var directDbContextUsage = 0;
        foreach (var file in context.SourceFiles.Where(f =>
            f.Extension == ".cs" && f.RelativePath.Contains("Controller")))
        {
            if (file.Content.Contains("DbContext") || file.Content.Contains("_context"))
            {
                directDbContextUsage++;
            }
        }

        if (directDbContextUsage > 3)
        {
            issues.Add(CreateIssue(
                "Controller에서 직접 DbContext 사용",
                "Controller가 DbContext에 직접 의존하면 테스트와 유지보수가 어렵습니다.",
                IssueSeverity.Minor,
                IssueCategory.DataArchitecture,
                suggestedFix: "Repository 또는 Service 레이어를 통해 데이터에 접근하세요."
            ));
        }
    }

    private void AnalyzeDataValidation(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        foreach (var file in context.SourceFiles.Where(f => f.Extension == ".cs"))
        {
            var content = file.Content;

            // DB 레벨 제약조건 체크
            if (content.Contains("[MaxLength(") || content.Contains(".HasMaxLength("))
            {
                strengths.Add("DB 레벨 최대 길이 제약 설정");
            }

            if (content.Contains("[Required]") || content.Contains(".IsRequired()"))
            {
                strengths.Add("DB 레벨 NOT NULL 제약 설정");
            }

            if (content.Contains(".HasCheckConstraint("))
            {
                strengths.Add("DB 레벨 CHECK 제약 설정");
            }
        }
    }

    private void AnalyzeMultiTenancy(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        foreach (var file in context.SourceFiles.Where(f => f.Extension == ".cs"))
        {
            var content = file.Content;

            // 멀티테넌시 패턴 체크
            if (content.Contains("TenantId") || content.Contains("ITenantContext") ||
                content.Contains("MultiTenant"))
            {
                strengths.Add("멀티테넌시 구현됨");

                // Global Query Filter로 테넌트 분리 체크
                if (content.Contains("HasQueryFilter") && content.Contains("TenantId"))
                {
                    strengths.Add("Global Query Filter로 테넌트 데이터 분리");
                }
                break;
            }
        }
    }
}
