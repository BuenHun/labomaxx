using System.Text.RegularExpressions;
using LaboMax.CLI.Models;

namespace LaboMax.CLI.Analyzers;

/// <summary>
/// Phase 4: Security Review (보안 분석)
/// OWASP Top 10 기반 보안 취약점 탐지
/// - SQL Injection
/// - XSS
/// - CSRF
/// - 인증/인가
/// - 시크릿 관리
/// - 의존성 취약점
/// </summary>
public sealed class Phase04_SecurityAnalyzer : PhaseAnalyzerBase
{
    public override int PhaseNumber => 4;
    public override string PhaseName => "Security";
    public override string Description => "OWASP Top 10 기반 보안 취약점 분석";

    protected override async Task AnalyzeCoreAsync(
        AnalysisContext context,
        List<Issue> issues,
        List<string> strengths,
        CancellationToken ct)
    {
        await Task.Run(() =>
        {
            AnalyzeInjectionVulnerabilities(context, issues, strengths);
            AnalyzeAuthenticationSecurity(context, issues, strengths);
            AnalyzeSecretManagement(context, issues, strengths);
            AnalyzeSecurityHeaders(context, issues, strengths);
            AnalyzeInputValidation(context, issues, strengths);
            AnalyzeDataProtection(context, issues, strengths);
        }, ct);
    }

    private void AnalyzeInjectionVulnerabilities(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var sqlInjectionRisk = false;
        var commandInjectionRisk = false;

        foreach (var file in context.SourceFiles.Where(f => f.Extension == ".cs"))
        {
            var content = file.Content;

            // SQL Injection 탐지 - 문자열 연결로 SQL 생성
            if (Regex.IsMatch(content, @"(""SELECT|""INSERT|""UPDATE|""DELETE)[^""]*""\s*\+\s*\w+"))
            {
                sqlInjectionRisk = true;
                issues.Add(CreateIssue(
                    "SQL Injection 취약점",
                    "문자열 연결로 SQL 쿼리를 생성하고 있습니다. SQL Injection 공격에 취약합니다.",
                    IssueSeverity.Critical,
                    IssueCategory.Security,
                    filePath: file.RelativePath,
                    suggestedFix: "파라미터화된 쿼리를 사용하세요.",
                    fixCode: @"// Before (취약)
var query = ""SELECT * FROM Users WHERE Id = "" + userId;

// After (안전)
var query = ""SELECT * FROM Users WHERE Id = @Id"";
await connection.QueryAsync(query, new { Id = userId });"
                ));
            }

            // $"..." 형태의 SQL 문자열 보간도 체크
            if (Regex.IsMatch(content, @"\$""(SELECT|INSERT|UPDATE|DELETE)[^""]*\{"))
            {
                sqlInjectionRisk = true;
                issues.Add(CreateIssue(
                    "SQL Injection 취약점 (문자열 보간)",
                    "문자열 보간($\"\")으로 SQL 쿼리를 생성하고 있습니다.",
                    IssueSeverity.Critical,
                    IssueCategory.Security,
                    filePath: file.RelativePath,
                    suggestedFix: "파라미터화된 쿼리를 사용하세요."
                ));
            }

            // Command Injection 탐지
            if (Regex.IsMatch(content, @"Process\.Start\([^)]*\+"))
            {
                commandInjectionRisk = true;
                issues.Add(CreateIssue(
                    "Command Injection 취약점",
                    "사용자 입력이 프로세스 실행에 사용될 수 있습니다.",
                    IssueSeverity.Critical,
                    IssueCategory.Security,
                    filePath: file.RelativePath,
                    suggestedFix: "사용자 입력을 검증하고 화이트리스트 방식을 사용하세요."
                ));
            }

            // XSS 탐지 - Html.Raw 사용
            if (content.Contains("Html.Raw(") && !content.Contains("HtmlEncoder"))
            {
                issues.Add(CreateIssue(
                    "XSS 취약점 가능성",
                    "Html.Raw()를 사용하면 XSS 공격에 취약할 수 있습니다.",
                    IssueSeverity.Major,
                    IssueCategory.Security,
                    filePath: file.RelativePath,
                    suggestedFix: "HtmlEncoder.Default.Encode()로 이스케이프하세요."
                ));
            }

            // Path Traversal 탐지
            if (Regex.IsMatch(content, @"Path\.(Combine|Join)\([^)]*\+") ||
                Regex.IsMatch(content, @"File\.(Read|Write|Open)[^(]*\([^)]*\+"))
            {
                issues.Add(CreateIssue(
                    "Path Traversal 취약점 가능성",
                    "파일 경로에 사용자 입력이 연결될 수 있습니다.",
                    IssueSeverity.Major,
                    IssueCategory.Security,
                    filePath: file.RelativePath,
                    suggestedFix: "Path.GetFullPath()로 정규화하고 기본 경로 내에 있는지 검증하세요.",
                    fixCode: @"// 안전한 파일 경로 처리
var basePath = Path.GetFullPath(_uploadDirectory);
var fullPath = Path.GetFullPath(Path.Combine(basePath, userFileName));

if (!fullPath.StartsWith(basePath))
{
    throw new SecurityException(""Invalid path"");
}"
                ));
            }
        }

        if (!sqlInjectionRisk)
        {
            strengths.Add("SQL Injection 취약점 패턴 미감지");
        }

        if (!commandInjectionRisk)
        {
            strengths.Add("Command Injection 취약점 패턴 미감지");
        }

        // ORM 사용 확인 (보안에 도움)
        var deps = context.Metadata.Dependencies;
        if (deps.Any(d => d.Name.Contains("EntityFramework") || d.Name.Contains("Dapper")))
        {
            strengths.Add("ORM/마이크로 ORM으로 SQL Injection 방어");
        }
    }

    private void AnalyzeAuthenticationSecurity(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var hasAuth = false;
        var hasJwt = false;
        var hasPasswordHashing = false;

        foreach (var file in context.SourceFiles.Where(f => f.Extension == ".cs"))
        {
            var content = file.Content;

            // 인증 관련 코드 확인
            if (content.Contains("[Authorize]") || content.Contains("UseAuthentication"))
            {
                hasAuth = true;
            }

            // JWT 사용 확인
            if (content.Contains("JwtBearer") || content.Contains("JwtSecurityToken"))
            {
                hasJwt = true;
            }

            // 비밀번호 해싱 확인
            if (content.Contains("BCrypt") || content.Contains("Argon2") ||
                content.Contains("PasswordHasher") || content.Contains("PBKDF2"))
            {
                hasPasswordHashing = true;
            }

            // 평문 비밀번호 저장 탐지
            if (Regex.IsMatch(content, @"Password\s*=\s*\w+(?!Hash)") &&
                !content.Contains("PasswordHash"))
            {
                issues.Add(CreateIssue(
                    "평문 비밀번호 저장 의심",
                    "비밀번호가 해싱되지 않고 저장되고 있을 수 있습니다.",
                    IssueSeverity.Critical,
                    IssueCategory.Security,
                    filePath: file.RelativePath,
                    suggestedFix: "BCrypt, Argon2, 또는 Identity의 PasswordHasher를 사용하세요."
                ));
            }

            // 하드코딩된 JWT 시크릿 탐지
            if (Regex.IsMatch(content, @"(SigningKey|SecretKey)\s*=\s*""[^""]{10,}"""))
            {
                issues.Add(CreateIssue(
                    "하드코딩된 JWT 시크릿",
                    "JWT 서명 키가 코드에 하드코딩되어 있습니다.",
                    IssueSeverity.Critical,
                    IssueCategory.Security,
                    filePath: file.RelativePath,
                    suggestedFix: "환경변수나 Key Vault에서 키를 로드하세요."
                ));
            }
        }

        if (hasAuth)
        {
            strengths.Add("인증/인가 구현됨 ([Authorize])");
        }

        if (hasJwt)
        {
            strengths.Add("JWT 토큰 기반 인증 사용");
        }

        if (hasPasswordHashing)
        {
            strengths.Add("안전한 비밀번호 해싱 사용");
        }

        // 의존성에서 보안 패키지 확인
        var deps = context.Metadata.Dependencies;
        if (deps.Any(d => d.Name.Contains("IdentityModel") || d.Name.Contains("Jwt")))
        {
            strengths.Add("보안 관련 패키지 사용");
        }
    }

    private void AnalyzeSecretManagement(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var secretPatterns = new[]
        {
            (@"api[_-]?key\s*[=:]\s*[""'][^""']{20,}[""']", "API Key"),
            (@"password\s*[=:]\s*[""'][^""']{8,}[""']", "Password"),
            (@"secret\s*[=:]\s*[""'][^""']{10,}[""']", "Secret"),
            (@"-----BEGIN (RSA |OPENSSH |PRIVATE )", "Private Key"),
            (@"aws[_-]?(access[_-]?key|secret)", "AWS Credentials"),
            (@"sk-[a-zA-Z0-9]{32,}", "OpenAI API Key"),
            (@"ghp_[a-zA-Z0-9]{36}", "GitHub Token"),
            (@"xox[baprs]-[a-zA-Z0-9-]+", "Slack Token")
        };

        foreach (var file in context.SourceFiles)
        {
            var content = file.Content;

            foreach (var (pattern, secretType) in secretPatterns)
            {
                if (Regex.IsMatch(content, pattern, RegexOptions.IgnoreCase))
                {
                    issues.Add(CreateIssue(
                        $"하드코딩된 {secretType}",
                        $"코드에 {secretType}가 하드코딩되어 있습니다. 이는 심각한 보안 취약점입니다.",
                        IssueSeverity.Critical,
                        IssueCategory.Security,
                        filePath: file.RelativePath,
                        suggestedFix: "환경변수, Azure Key Vault, AWS Secrets Manager, 또는 DPAPI를 사용하세요."
                    ));
                    break; // 파일당 하나만 보고
                }
            }
        }

        // 시크릿 관리 패키지 확인
        var deps = context.Metadata.Dependencies;
        if (deps.Any(d =>
            d.Name.Contains("KeyVault") ||
            d.Name.Contains("SecretsManager") ||
            d.Name.Contains("ProtectedData")))
        {
            strengths.Add("시크릿 관리 서비스 사용");
        }

        // .env.example 확인
        if (File.Exists(Path.Combine(context.ProjectPath, ".env.example")))
        {
            strengths.Add(".env.example로 필요한 환경변수 문서화");
        }
    }

    private void AnalyzeSecurityHeaders(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var hasSecurityHeaders = false;
        var hasHsts = false;
        var hasCsp = false;

        foreach (var file in context.SourceFiles.Where(f => f.Extension == ".cs"))
        {
            var content = file.Content;

            // HSTS 설정 확인
            if (content.Contains("UseHsts") || content.Contains("Strict-Transport-Security"))
            {
                hasHsts = true;
            }

            // CSP 설정 확인
            if (content.Contains("Content-Security-Policy"))
            {
                hasCsp = true;
            }

            // 보안 헤더 미들웨어 확인
            if (content.Contains("AddAntiforgery") || content.Contains("UseXXssProtection"))
            {
                hasSecurityHeaders = true;
            }

            // CORS 설정 확인
            if (content.Contains("AddCors") || content.Contains("UseCors"))
            {
                hasSecurityHeaders = true;

                // 와일드카드 CORS 탐지
                if (content.Contains("AllowAnyOrigin") && content.Contains("AllowCredentials"))
                {
                    issues.Add(CreateIssue(
                        "위험한 CORS 설정",
                        "AllowAnyOrigin과 AllowCredentials를 함께 사용하면 보안 위험이 있습니다.",
                        IssueSeverity.Major,
                        IssueCategory.Security,
                        filePath: file.RelativePath,
                        suggestedFix: "허용할 Origin을 명시적으로 지정하세요."
                    ));
                }
            }
        }

        if (hasHsts)
        {
            strengths.Add("HSTS (HTTP Strict Transport Security) 설정됨");
        }

        if (hasCsp)
        {
            strengths.Add("Content Security Policy 설정됨");
        }

        if (hasSecurityHeaders)
        {
            strengths.Add("보안 헤더 미들웨어 사용");
        }

        // 웹 프로젝트인데 보안 설정이 없는 경우
        if (context.Metadata.ProjectType == ProjectType.DotNetWeb && !hasSecurityHeaders && !hasHsts)
        {
            issues.Add(CreateIssue(
                "보안 헤더 누락",
                "보안 헤더(HSTS, X-Frame-Options, CSP 등)가 설정되지 않았습니다.",
                IssueSeverity.Major,
                IssueCategory.Security,
                suggestedFix: "NWebsec 또는 직접 보안 헤더를 추가하세요."
            ));
        }
    }

    private void AnalyzeInputValidation(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var hasValidation = false;
        var hasFluentValidation = false;

        foreach (var file in context.SourceFiles.Where(f => f.Extension == ".cs"))
        {
            var content = file.Content;

            // Data Annotations 사용 확인
            if (Regex.IsMatch(content, @"\[(Required|MaxLength|MinLength|Range|RegularExpression)\]"))
            {
                hasValidation = true;
            }

            // FluentValidation 사용 확인
            if (content.Contains("AbstractValidator<") || content.Contains("RuleFor("))
            {
                hasFluentValidation = true;
            }

            // ModelState.IsValid 확인
            if (content.Contains("ModelState.IsValid"))
            {
                hasValidation = true;
            }
        }

        // FluentValidation 패키지 확인
        if (context.Metadata.Dependencies.Any(d => d.Name.Contains("FluentValidation")))
        {
            hasFluentValidation = true;
        }

        if (hasFluentValidation)
        {
            strengths.Add("FluentValidation으로 입력 검증");
        }
        else if (hasValidation)
        {
            strengths.Add("Data Annotations로 입력 검증");
        }
        else if (context.Metadata.ProjectType == ProjectType.DotNetWeb)
        {
            issues.Add(CreateIssue(
                "입력 검증 누락",
                "입력 검증 로직이 감지되지 않았습니다. 모든 사용자 입력은 검증되어야 합니다.",
                IssueSeverity.Major,
                IssueCategory.Security,
                suggestedFix: "FluentValidation 또는 Data Annotations를 사용하세요."
            ));
        }
    }

    private void AnalyzeDataProtection(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var hasEncryption = false;
        var hasDataProtection = false;

        foreach (var file in context.SourceFiles.Where(f => f.Extension == ".cs"))
        {
            var content = file.Content;

            // 암호화 사용 확인
            if (content.Contains("Aes.") || content.Contains("RSA.") ||
                content.Contains("ProtectedData") || content.Contains("IDataProtector"))
            {
                hasEncryption = true;
            }

            // ASP.NET Core Data Protection 확인
            if (content.Contains("AddDataProtection") || content.Contains("IDataProtectionProvider"))
            {
                hasDataProtection = true;
            }
        }

        if (hasEncryption || hasDataProtection)
        {
            strengths.Add("데이터 암호화 구현됨");
        }

        // HTTPS 강제 확인
        foreach (var file in context.SourceFiles.Where(f => f.Extension == ".cs"))
        {
            if (file.Content.Contains("UseHttpsRedirection") || file.Content.Contains("RequireHttps"))
            {
                strengths.Add("HTTPS 강제 적용됨");
                break;
            }
        }
    }
}
