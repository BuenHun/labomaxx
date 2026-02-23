using System.Text.RegularExpressions;
using LaboMax.CLI.Models;

namespace LaboMax.CLI.Analyzers;

/// <summary>
/// Phase 10: Frontend Architecture (프론트엔드)
/// - 컴포넌트 아키텍처
/// - 상태 관리
/// - 렌더링 전략
/// - 접근성 (a11y)
/// - Core Web Vitals
/// - SEO
/// </summary>
public sealed class Phase10_FrontendAnalyzer : PhaseAnalyzerBase
{
    public override int PhaseNumber => 10;
    public override string PhaseName => "Frontend Architecture";
    public override string Description => "프론트엔드 아키텍처, 접근성, 성능 분석";

    protected override async Task AnalyzeCoreAsync(
        AnalysisContext context,
        List<Issue> issues,
        List<string> strengths,
        CancellationToken ct)
    {
        // 프론트엔드 파일 존재 확인
        var hasFrontend = context.SourceFiles.Any(f =>
            f.Extension is ".tsx" or ".jsx" or ".vue" or ".svelte") ||
            context.Metadata.ProjectType == ProjectType.DotNetWinUI;

        if (!hasFrontend)
        {
            strengths.Add("N/A - 프론트엔드 프로젝트 아님");
            return;
        }

        await Task.Run(() =>
        {
            AnalyzeComponentArchitecture(context, issues, strengths);
            AnalyzeStateManagement(context, issues, strengths);
            AnalyzeAccessibility(context, issues, strengths);
            AnalyzePerformance(context, issues, strengths);
            AnalyzeDesignSystem(context, issues, strengths);
            AnalyzeErrorBoundaries(context, issues, strengths);
            AnalyzeSeo(context, issues, strengths);
        }, ct);
    }

    private void AnalyzeComponentArchitecture(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var componentFiles = context.SourceFiles.Where(f =>
            f.Extension is ".tsx" or ".jsx" or ".vue" or ".svelte").ToList();

        if (componentFiles.Count == 0) return;

        // Atomic Design 패턴 체크
        var hasAtomicDesign = Directory.Exists(Path.Combine(context.ProjectPath, "src", "components", "atoms")) ||
                              Directory.Exists(Path.Combine(context.ProjectPath, "src", "components", "molecules")) ||
                              Directory.Exists(Path.Combine(context.ProjectPath, "components", "ui"));

        if (hasAtomicDesign)
        {
            strengths.Add("Atomic Design 컴포넌트 구조");
        }

        // 컴포넌트 크기 분석
        var largeComponents = componentFiles.Where(f => f.LineCount > 300).ToList();
        if (largeComponents.Count > 0)
        {
            issues.Add(CreateIssue(
                "대형 컴포넌트 감지",
                $"{largeComponents.Count}개 컴포넌트가 300줄 이상입니다. 분리를 고려하세요.",
                IssueSeverity.Minor,
                IssueCategory.Frontend,
                suggestedFix: "컴포넌트를 더 작은 단위로 분리하세요."
            ));
        }

        // Custom Hooks 사용 체크 (React)
        var hasCustomHooks = componentFiles.Any(f =>
            f.Content.Contains("function use") || f.Content.Contains("const use"));

        if (hasCustomHooks)
        {
            strengths.Add("Custom Hooks로 로직 재사용");
        }

        // 타입스크립트 사용 체크
        var tsxFiles = componentFiles.Count(f => f.Extension == ".tsx");
        var jsxFiles = componentFiles.Count(f => f.Extension == ".jsx");

        if (tsxFiles > jsxFiles)
        {
            strengths.Add("TypeScript로 타입 안전성 확보");
        }
        else if (jsxFiles > 0 && tsxFiles == 0)
        {
            issues.Add(CreateIssue(
                "JavaScript만 사용 중",
                "TypeScript를 사용하면 타입 안전성과 개발 경험이 향상됩니다.",
                IssueSeverity.Minor,
                IssueCategory.Frontend,
                suggestedFix: ".jsx 파일을 .tsx로 마이그레이션하세요."
            ));
        }
    }

    private void AnalyzeStateManagement(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var packageJson = Path.Combine(context.ProjectPath, "package.json");
        var content = File.Exists(packageJson) ? File.ReadAllText(packageJson) : "";

        // 상태 관리 라이브러리 체크
        if (content.Contains("redux") || content.Contains("@reduxjs/toolkit"))
        {
            strengths.Add("Redux로 전역 상태 관리");
        }

        if (content.Contains("zustand"))
        {
            strengths.Add("Zustand로 경량 상태 관리");
        }

        if (content.Contains("jotai") || content.Contains("recoil"))
        {
            strengths.Add("Atomic 상태 관리 (Jotai/Recoil)");
        }

        if (content.Contains("@tanstack/react-query") || content.Contains("swr"))
        {
            strengths.Add("서버 상태 관리 라이브러리 사용 (React Query/SWR)");
        }

        // Props Drilling 감지
        foreach (var file in context.SourceFiles.Where(f => f.Extension is ".tsx" or ".jsx").Take(30))
        {
            var propsCount = Regex.Matches(file.Content, @"props\.\w+").Count;
            if (propsCount > 15)
            {
                issues.Add(CreateIssue(
                    "Props Drilling 의심",
                    $"{file.RelativePath}에서 과도한 props 사용이 감지되었습니다.",
                    IssueSeverity.Minor,
                    IssueCategory.Frontend,
                    filePath: file.RelativePath,
                    suggestedFix: "Context API 또는 상태 관리 라이브러리를 고려하세요."
                ));
                break;
            }
        }
    }

    private void AnalyzeAccessibility(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var a11yIssueCount = 0;
        var hasAriaLabels = false;
        var hasSemanticHtml = false;

        foreach (var file in context.SourceFiles.Where(f => f.Extension is ".tsx" or ".jsx" or ".vue"))
        {
            var content = file.Content;

            // ARIA 레이블 사용 체크
            if (content.Contains("aria-label") || content.Contains("aria-describedby"))
            {
                hasAriaLabels = true;
            }

            // 시맨틱 HTML 체크
            if (content.Contains("<main") || content.Contains("<nav") ||
                content.Contains("<article") || content.Contains("<section"))
            {
                hasSemanticHtml = true;
            }

            // 접근성 문제 패턴 탐지
            // onClick만 있고 키보드 이벤트 없는 div
            if (Regex.IsMatch(content, @"<div[^>]*onClick[^>]*>(?!.*onKeyDown|.*onKeyPress)"))
            {
                a11yIssueCount++;
            }

            // img 태그에 alt 없음
            if (Regex.IsMatch(content, @"<img[^>]*(?!alt=)[^>]*>"))
            {
                a11yIssueCount++;
            }
        }

        if (hasAriaLabels)
        {
            strengths.Add("ARIA 레이블로 접근성 향상");
        }

        if (hasSemanticHtml)
        {
            strengths.Add("시맨틱 HTML 사용");
        }

        if (a11yIssueCount > 3)
        {
            issues.Add(CreateIssue(
                "접근성(a11y) 개선 필요",
                $"{a11yIssueCount}개 접근성 문제가 감지되었습니다.",
                IssueSeverity.Major,
                IssueCategory.Frontend,
                suggestedFix: "eslint-plugin-jsx-a11y를 사용하고 WCAG 2.1 AA 기준을 준수하세요."
            ));
        }

        // a11y 린팅 도구 체크
        var packageJson = Path.Combine(context.ProjectPath, "package.json");
        if (File.Exists(packageJson))
        {
            var pkg = File.ReadAllText(packageJson);
            if (pkg.Contains("eslint-plugin-jsx-a11y") || pkg.Contains("@axe-core"))
            {
                strengths.Add("접근성 린팅 도구 설정됨");
            }
        }
    }

    private void AnalyzePerformance(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        foreach (var file in context.SourceFiles.Where(f => f.Extension is ".tsx" or ".jsx"))
        {
            var content = file.Content;

            // React.memo 사용
            if (content.Contains("React.memo") || content.Contains("memo("))
            {
                strengths.Add("React.memo로 리렌더링 최적화");
            }

            // useMemo/useCallback 사용
            if (content.Contains("useMemo") || content.Contains("useCallback"))
            {
                strengths.Add("useMemo/useCallback으로 메모이제이션");
            }

            // lazy loading
            if (content.Contains("React.lazy") || content.Contains("Suspense"))
            {
                strengths.Add("코드 스플리팅 (React.lazy)");
            }

            // 불필요한 리렌더링 유발 패턴
            // 인라인 객체/배열 생성
            if (Regex.IsMatch(content, @"style=\{\{[^}]+\}\}"))
            {
                issues.Add(CreateIssue(
                    "인라인 스타일 객체 사용",
                    "매 렌더링마다 새 객체가 생성되어 불필요한 리렌더링이 발생합니다.",
                    IssueSeverity.Minor,
                    IssueCategory.Frontend,
                    filePath: file.RelativePath,
                    suggestedFix: "스타일을 컴포넌트 외부에 정의하거나 CSS-in-JS를 사용하세요."
                ));
                break;
            }
        }

        // 번들 분석 도구 체크
        var packageJson = Path.Combine(context.ProjectPath, "package.json");
        if (File.Exists(packageJson))
        {
            var pkg = File.ReadAllText(packageJson);
            if (pkg.Contains("webpack-bundle-analyzer") || pkg.Contains("source-map-explorer"))
            {
                strengths.Add("번들 크기 분석 도구 설정됨");
            }

            // 이미지 최적화
            if (pkg.Contains("next/image") || pkg.Contains("sharp") || pkg.Contains("imagemin"))
            {
                strengths.Add("이미지 최적화 설정됨");
            }
        }
    }

    private void AnalyzeDesignSystem(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var packageJson = Path.Combine(context.ProjectPath, "package.json");
        if (!File.Exists(packageJson)) return;

        var content = File.ReadAllText(packageJson);

        // 디자인 시스템/UI 라이브러리 체크
        if (content.Contains("@mui") || content.Contains("@chakra-ui") ||
            content.Contains("antd") || content.Contains("@radix-ui"))
        {
            strengths.Add("UI 컴포넌트 라이브러리 사용");
        }

        // Storybook 체크
        if (content.Contains("@storybook"))
        {
            strengths.Add("Storybook으로 컴포넌트 문서화");
        }

        // CSS-in-JS 또는 Tailwind 체크
        if (content.Contains("styled-components") || content.Contains("@emotion"))
        {
            strengths.Add("CSS-in-JS로 스타일 캡슐화");
        }

        if (content.Contains("tailwindcss"))
        {
            strengths.Add("Tailwind CSS로 유틸리티 기반 스타일링");
        }

        // 디자인 토큰 체크
        var hasDesignTokens = File.Exists(Path.Combine(context.ProjectPath, "design-tokens.json")) ||
                              Directory.Exists(Path.Combine(context.ProjectPath, "tokens"));

        if (hasDesignTokens)
        {
            strengths.Add("디자인 토큰으로 일관성 유지");
        }
    }

    private void AnalyzeErrorBoundaries(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var hasErrorBoundary = false;

        foreach (var file in context.SourceFiles.Where(f => f.Extension is ".tsx" or ".jsx"))
        {
            if (file.Content.Contains("ErrorBoundary") ||
                file.Content.Contains("componentDidCatch") ||
                file.Content.Contains("getDerivedStateFromError"))
            {
                hasErrorBoundary = true;
                break;
            }
        }

        if (hasErrorBoundary)
        {
            strengths.Add("Error Boundary로 에러 격리");
        }
        else
        {
            var reactComponents = context.SourceFiles.Count(f => f.Extension is ".tsx" or ".jsx");
            if (reactComponents > 10)
            {
                issues.Add(CreateIssue(
                    "Error Boundary 없음",
                    "컴포넌트 에러가 전체 앱을 크래시시킬 수 있습니다.",
                    IssueSeverity.Minor,
                    IssueCategory.Frontend,
                    suggestedFix: "react-error-boundary 라이브러리를 사용하세요."
                ));
            }
        }
    }

    private void AnalyzeSeo(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        // Next.js/Nuxt.js SEO 기능 체크
        var packageJson = Path.Combine(context.ProjectPath, "package.json");
        if (!File.Exists(packageJson)) return;

        var content = File.ReadAllText(packageJson);

        if (content.Contains("\"next\"") || content.Contains("nuxt"))
        {
            strengths.Add("SSR 프레임워크로 SEO 최적화 가능");
        }

        // next-seo, react-helmet 체크
        if (content.Contains("next-seo") || content.Contains("react-helmet"))
        {
            strengths.Add("메타 태그 관리 라이브러리 사용");
        }

        // robots.txt, sitemap 체크
        var hasRobots = File.Exists(Path.Combine(context.ProjectPath, "public", "robots.txt"));
        var hasSitemap = File.Exists(Path.Combine(context.ProjectPath, "public", "sitemap.xml")) ||
                         content.Contains("next-sitemap");

        if (hasRobots)
        {
            strengths.Add("robots.txt 설정됨");
        }

        if (hasSitemap)
        {
            strengths.Add("사이트맵 생성 설정됨");
        }
    }
}
