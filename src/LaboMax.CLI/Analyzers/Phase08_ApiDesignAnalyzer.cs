using System.Text.RegularExpressions;
using LaboMax.CLI.Models;

namespace LaboMax.CLI.Analyzers;

/// <summary>
/// Phase 8: API Design & Integration (API 설계)
/// - RESTful 설계 품질
/// - Request/Response 설계
/// - 버저닝 전략
/// - 에러 응답 형식
/// - API 문서화
/// - Rate Limiting
/// - Idempotency
/// </summary>
public sealed class Phase08_ApiDesignAnalyzer : PhaseAnalyzerBase
{
    public override int PhaseNumber => 8;
    public override string PhaseName => "API Design";
    public override string Description => "API 설계, 문서화, Rate Limiting 분석";

    protected override async Task AnalyzeCoreAsync(
        AnalysisContext context,
        List<Issue> issues,
        List<string> strengths,
        CancellationToken ct)
    {
        // 웹 프로젝트가 아니면 N/A
        if (context.Metadata.ProjectType != ProjectType.DotNetWeb &&
            context.Metadata.ProjectType != ProjectType.NodeJs)
        {
            strengths.Add("N/A - API 프로젝트 아님");
            return;
        }

        await Task.Run(() =>
        {
            AnalyzeRestfulDesign(context, issues, strengths);
            AnalyzeRequestResponseDesign(context, issues, strengths);
            AnalyzeVersioning(context, issues, strengths);
            AnalyzeErrorHandling(context, issues, strengths);
            AnalyzeApiDocumentation(context, issues, strengths);
            AnalyzeRateLimiting(context, issues, strengths);
            AnalyzeIdempotency(context, issues, strengths);
            AnalyzePagination(context, issues, strengths);
        }, ct);
    }

    private void AnalyzeRestfulDesign(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var hasControllers = false;
        var hasMinimalApi = false;
        var httpMethodUsage = new Dictionary<string, int>
        {
            { "GET", 0 }, { "POST", 0 }, { "PUT", 0 }, { "PATCH", 0 }, { "DELETE", 0 }
        };

        foreach (var file in context.SourceFiles.Where(f => f.Extension == ".cs"))
        {
            var content = file.Content;

            // Controller 패턴 감지
            if (content.Contains(": ControllerBase") || content.Contains(": Controller"))
            {
                hasControllers = true;
            }

            // Minimal API 감지
            if (content.Contains("MapGet") || content.Contains("MapPost"))
            {
                hasMinimalApi = true;
            }

            // HTTP 메서드 사용 빈도
            foreach (var method in httpMethodUsage.Keys.ToList())
            {
                var pattern = $@"\[Http{method}\]|Map{method}\(";
                httpMethodUsage[method] += Regex.Matches(content, pattern, RegexOptions.IgnoreCase).Count;
            }

            // 잘못된 HTTP 메서드 사용 감지
            // GET with [FromBody] (안티패턴)
            if (Regex.IsMatch(content, @"\[HttpGet.*\][\s\S]*?\[FromBody\]"))
            {
                issues.Add(CreateIssue(
                    "GET 요청에 Body 사용",
                    "GET 요청은 Body를 가지지 않아야 합니다. Query 파라미터를 사용하세요.",
                    IssueSeverity.Major,
                    IssueCategory.ApiDesign,
                    filePath: file.RelativePath,
                    suggestedFix: "[FromQuery] 또는 Route 파라미터를 사용하세요."
                ));
            }

            // DELETE returning body (권장하지 않음)
            if (Regex.IsMatch(content, @"\[HttpDelete.*\][\s\S]{0,200}return\s+Ok\("))
            {
                issues.Add(CreateIssue(
                    "DELETE가 Body 반환",
                    "DELETE는 일반적으로 204 No Content를 반환해야 합니다.",
                    IssueSeverity.Minor,
                    IssueCategory.ApiDesign,
                    filePath: file.RelativePath,
                    suggestedFix: "return NoContent();를 사용하세요."
                ));
            }
        }

        if (hasControllers)
        {
            strengths.Add("Controller 기반 API 구조");
        }

        if (hasMinimalApi)
        {
            strengths.Add("Minimal API 사용");
        }

        // HTTP 메서드 다양성 체크
        var methodsUsed = httpMethodUsage.Count(kv => kv.Value > 0);
        if (methodsUsed >= 4)
        {
            strengths.Add("RESTful HTTP 메서드 다양하게 활용");
        }
        else if (methodsUsed < 2)
        {
            issues.Add(CreateIssue(
                "HTTP 메서드 활용 부족",
                "GET, POST만 사용하고 있습니다. PUT, PATCH, DELETE도 적절히 사용하세요.",
                IssueSeverity.Minor,
                IssueCategory.ApiDesign
            ));
        }
    }

    private void AnalyzeRequestResponseDesign(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var hasEnvelope = false;
        var hasTypedResponses = false;

        foreach (var file in context.SourceFiles.Where(f => f.Extension == ".cs"))
        {
            var content = file.Content;

            // 응답 Envelope 패턴 체크
            if (content.Contains("ApiResponse<") || content.Contains("Result<") ||
                content.Contains("ResponseEnvelope"))
            {
                hasEnvelope = true;
            }

            // ActionResult<T> 사용 체크
            if (Regex.IsMatch(content, @"ActionResult<\w+>"))
            {
                hasTypedResponses = true;
            }

            // IActionResult만 사용 (타입 안전성 부족)
            if (content.Contains("IActionResult") && !content.Contains("ActionResult<"))
            {
                var controllerMatch = Regex.Match(content, @"class\s+(\w+)Controller");
                if (controllerMatch.Success)
                {
                    issues.Add(CreateIssue(
                        "IActionResult 대신 ActionResult<T> 권장",
                        "ActionResult<T>를 사용하면 타입 안전성과 OpenAPI 스펙 생성이 향상됩니다.",
                        IssueSeverity.Minor,
                        IssueCategory.ApiDesign,
                        filePath: file.RelativePath,
                        suggestedFix: "ActionResult<YourResponseType>을 사용하세요."
                    ));
                    break; // 한 번만 보고
                }
            }
        }

        if (hasEnvelope)
        {
            strengths.Add("일관된 응답 Envelope 패턴 사용");
        }

        if (hasTypedResponses)
        {
            strengths.Add("타입화된 ActionResult<T> 사용");
        }
    }

    private void AnalyzeVersioning(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var hasVersioning = false;

        foreach (var file in context.SourceFiles.Where(f => f.Extension == ".cs"))
        {
            var content = file.Content;

            // API 버저닝 체크
            if (content.Contains("[ApiVersion") || content.Contains("AddApiVersioning") ||
                content.Contains("/api/v1") || content.Contains("/api/v2"))
            {
                hasVersioning = true;
                break;
            }
        }

        if (hasVersioning)
        {
            strengths.Add("API 버저닝 구현됨");
        }
        else
        {
            issues.Add(CreateIssue(
                "API 버저닝 없음",
                "API 버저닝이 없으면 breaking changes 시 기존 클라이언트가 영향받습니다.",
                IssueSeverity.Minor,
                IssueCategory.ApiDesign,
                suggestedFix: "URL 기반 (/api/v1) 또는 Header 기반 버저닝을 구현하세요.",
                fixCode: """
                    // Startup.cs 또는 Program.cs
                    builder.Services.AddApiVersioning(options =>
                    {
                        options.DefaultApiVersion = new ApiVersion(1, 0);
                        options.AssumeDefaultVersionWhenUnspecified = true;
                        options.ReportApiVersions = true;
                    });
                    """
            ));
        }
    }

    private void AnalyzeErrorHandling(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var hasGlobalErrorHandler = false;
        var hasProblemDetails = false;

        foreach (var file in context.SourceFiles.Where(f => f.Extension == ".cs"))
        {
            var content = file.Content;

            // 전역 예외 처리 체크
            if (content.Contains("UseExceptionHandler") || content.Contains("IExceptionHandler") ||
                content.Contains("ExceptionMiddleware"))
            {
                hasGlobalErrorHandler = true;
            }

            // RFC 7807 Problem Details 체크
            if (content.Contains("ProblemDetails") || content.Contains("ValidationProblemDetails"))
            {
                hasProblemDetails = true;
            }
        }

        if (hasGlobalErrorHandler)
        {
            strengths.Add("전역 예외 처리 설정됨");
        }
        else
        {
            issues.Add(CreateIssue(
                "전역 예외 처리 없음",
                "처리되지 않은 예외가 스택 트레이스를 노출할 수 있습니다.",
                IssueSeverity.Major,
                IssueCategory.ApiDesign,
                suggestedFix: "UseExceptionHandler 또는 커스텀 미들웨어를 추가하세요."
            ));
        }

        if (hasProblemDetails)
        {
            strengths.Add("RFC 7807 ProblemDetails 에러 형식 사용");
        }
    }

    private void AnalyzeApiDocumentation(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var hasSwagger = context.Metadata.Dependencies.Any(d =>
            d.Name.Contains("Swagger", StringComparison.OrdinalIgnoreCase) ||
            d.Name.Contains("Swashbuckle", StringComparison.OrdinalIgnoreCase) ||
            d.Name.Contains("NSwag", StringComparison.OrdinalIgnoreCase));

        var hasOpenApi = File.Exists(Path.Combine(context.ProjectPath, "openapi.json")) ||
                         File.Exists(Path.Combine(context.ProjectPath, "openapi.yaml")) ||
                         File.Exists(Path.Combine(context.ProjectPath, "swagger.json"));

        if (hasSwagger)
        {
            strengths.Add("Swagger/OpenAPI 문서화 설정됨");
        }
        else if (context.Metadata.ProjectType == ProjectType.DotNetWeb)
        {
            issues.Add(CreateIssue(
                "API 문서화 없음",
                "Swagger/OpenAPI 문서가 없으면 API 사용이 어렵습니다.",
                IssueSeverity.Minor,
                IssueCategory.ApiDesign,
                suggestedFix: "Swashbuckle.AspNetCore를 추가하세요.",
                fixCode: """
                    // Program.cs
                    builder.Services.AddEndpointsApiExplorer();
                    builder.Services.AddSwaggerGen();

                    // ...

                    app.UseSwagger();
                    app.UseSwaggerUI();
                    """,
                isQuickWin: true
            ));
        }

        // XML 주석 체크
        foreach (var file in context.SourceFiles.Where(f => f.Extension == ".cs").Take(20))
        {
            if (file.Content.Contains("/// <summary>"))
            {
                strengths.Add("XML 문서 주석 사용");
                break;
            }
        }
    }

    private void AnalyzeRateLimiting(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var hasRateLimiting = false;

        foreach (var file in context.SourceFiles.Where(f => f.Extension == ".cs"))
        {
            var content = file.Content;

            if (content.Contains("AddRateLimiter") || content.Contains("UseRateLimiter") ||
                content.Contains("RateLimitPolicy") || content.Contains("AspNetCoreRateLimit"))
            {
                hasRateLimiting = true;
                break;
            }
        }

        if (hasRateLimiting)
        {
            strengths.Add("Rate Limiting 구현됨");
        }
        else if (context.Metadata.ProjectType == ProjectType.DotNetWeb)
        {
            issues.Add(CreateIssue(
                "Rate Limiting 없음",
                "Rate Limiting이 없으면 DoS 공격에 취약합니다.",
                IssueSeverity.Major,
                IssueCategory.ApiDesign,
                suggestedFix: ".NET 7+ AddRateLimiter 또는 AspNetCoreRateLimit를 사용하세요.",
                fixCode: """
                    // Program.cs (.NET 7+)
                    builder.Services.AddRateLimiter(options =>
                    {
                        options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
                            RateLimitPartition.GetFixedWindowLimiter(
                                partitionKey: context.User?.Identity?.Name ?? context.Connection.RemoteIpAddress?.ToString() ?? "anonymous",
                                factory: _ => new FixedWindowRateLimiterOptions
                                {
                                    PermitLimit = 100,
                                    Window = TimeSpan.FromMinutes(1)
                                }));
                        options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
                    });

                    app.UseRateLimiter();
                    """
            ));
        }
    }

    private void AnalyzeIdempotency(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var hasIdempotency = false;

        foreach (var file in context.SourceFiles.Where(f => f.Extension == ".cs"))
        {
            var content = file.Content;

            if (content.Contains("IdempotencyKey") || content.Contains("Idempotent") ||
                content.Contains("X-Idempotency-Key") || content.Contains("X-Request-Id"))
            {
                hasIdempotency = true;
                break;
            }
        }

        if (hasIdempotency)
        {
            strengths.Add("Idempotency 키 구현됨");
        }
    }

    private void AnalyzePagination(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var hasPagination = false;
        var usesCursorPagination = false;

        foreach (var file in context.SourceFiles.Where(f => f.Extension == ".cs"))
        {
            var content = file.Content;

            // 페이지네이션 패턴 체크
            if (content.Contains("PageNumber") || content.Contains("PageSize") ||
                content.Contains("Skip(") || content.Contains("Take("))
            {
                hasPagination = true;
            }

            // Cursor 기반 페이지네이션 체크
            if (content.Contains("Cursor") || content.Contains("ContinuationToken") ||
                content.Contains("NextPage") || content.Contains("after:"))
            {
                usesCursorPagination = true;
            }
        }

        if (usesCursorPagination)
        {
            strengths.Add("Cursor 기반 페이지네이션 사용 (권장)");
        }
        else if (hasPagination)
        {
            strengths.Add("Offset 기반 페이지네이션 사용");
        }
    }
}
