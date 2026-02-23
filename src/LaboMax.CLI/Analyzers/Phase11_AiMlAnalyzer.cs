using System.Text.RegularExpressions;
using LaboMax.CLI.Models;

namespace LaboMax.CLI.Analyzers;

/// <summary>
/// Phase 11: AI/ML Integration (AI/ML 통합)
/// - 모델 통합 패턴
/// - 프롬프트 엔지니어링
/// - 비용 관리
/// - 출력 검증
/// - RAG 아키텍처
/// - 스트리밍 & UX
/// </summary>
public sealed class Phase11_AiMlAnalyzer : PhaseAnalyzerBase
{
    public override int PhaseNumber => 11;
    public override string PhaseName => "AI/ML Integration";
    public override string Description => "AI/ML 통합, 프롬프트 관리, 비용 최적화 분석";

    protected override async Task AnalyzeCoreAsync(
        AnalysisContext context,
        List<Issue> issues,
        List<string> strengths,
        CancellationToken ct)
    {
        // AI/ML 관련 의존성 체크
        var hasAiDependencies = context.Metadata.Dependencies.Any(d =>
            d.Name.Contains("OpenAI", StringComparison.OrdinalIgnoreCase) ||
            d.Name.Contains("Anthropic", StringComparison.OrdinalIgnoreCase) ||
            d.Name.Contains("Semantic", StringComparison.OrdinalIgnoreCase) ||
            d.Name.Contains("LangChain", StringComparison.OrdinalIgnoreCase) ||
            d.Name.Contains("ML.NET", StringComparison.OrdinalIgnoreCase) ||
            d.Name.Contains("Ollama", StringComparison.OrdinalIgnoreCase));

        if (!hasAiDependencies)
        {
            // 코드에서 AI 관련 패턴 확인
            var hasAiPatterns = context.SourceFiles.Any(f =>
                f.Content.Contains("ChatCompletion") ||
                f.Content.Contains("OpenAI") ||
                f.Content.Contains("Claude") ||
                f.Content.Contains("LLM"));

            if (!hasAiPatterns)
            {
                strengths.Add("N/A - AI/ML 기능 없음");
                return;
            }
        }

        await Task.Run(() =>
        {
            AnalyzeModelIntegration(context, issues, strengths);
            AnalyzePromptEngineering(context, issues, strengths);
            AnalyzeCostManagement(context, issues, strengths);
            AnalyzeOutputValidation(context, issues, strengths);
            AnalyzeRagArchitecture(context, issues, strengths);
            AnalyzeStreaming(context, issues, strengths);
            AnalyzeFallbackStrategy(context, issues, strengths);
        }, ct);
    }

    private void AnalyzeModelIntegration(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var hasOpenAi = false;
        var hasAnthropic = false;
        var hasOllama = false;
        var hasSemanticKernel = false;

        foreach (var dep in context.Metadata.Dependencies)
        {
            if (dep.Name.Contains("OpenAI", StringComparison.OrdinalIgnoreCase)) hasOpenAi = true;
            if (dep.Name.Contains("Anthropic", StringComparison.OrdinalIgnoreCase)) hasAnthropic = true;
            if (dep.Name.Contains("SemanticKernel", StringComparison.OrdinalIgnoreCase)) hasSemanticKernel = true;
        }

        foreach (var file in context.SourceFiles.Where(f => f.Extension == ".cs"))
        {
            if (file.Content.Contains("Ollama") || file.Content.Contains("localhost:11434"))
            {
                hasOllama = true;
            }
        }

        if (hasOpenAi) strengths.Add("OpenAI API 통합");
        if (hasAnthropic) strengths.Add("Anthropic Claude 통합");
        if (hasOllama) strengths.Add("Ollama 로컬 LLM 지원");
        if (hasSemanticKernel) strengths.Add("Semantic Kernel 프레임워크 사용");

        // Multi-provider 지원 체크
        var providerCount = new[] { hasOpenAi, hasAnthropic, hasOllama }.Count(x => x);
        if (providerCount > 1)
        {
            strengths.Add("Multi-LLM Provider 지원 (폴백 가능)");
        }

        // API 키 하드코딩 체크
        foreach (var file in context.SourceFiles)
        {
            if (Regex.IsMatch(file.Content, @"sk-[a-zA-Z0-9]{20,}") ||
                Regex.IsMatch(file.Content, @"sk-ant-api[a-zA-Z0-9-]{20,}"))
            {
                issues.Add(CreateIssue(
                    "LLM API 키 하드코딩",
                    "OpenAI/Anthropic API 키가 코드에 포함되어 있습니다.",
                    IssueSeverity.Critical,
                    IssueCategory.AiMl,
                    filePath: file.RelativePath,
                    suggestedFix: "환경변수 또는 Key Vault를 사용하세요."
                ));
                break;
            }
        }
    }

    private void AnalyzePromptEngineering(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var hasSystemPrompt = false;

        // Prompts 디렉토리 체크
        var promptsDir = Path.Combine(context.ProjectPath, "Prompts");
        var promptsDirAlt = Path.Combine(context.ProjectPath, "prompts");
        if (Directory.Exists(promptsDir) || Directory.Exists(promptsDirAlt))
        {
            strengths.Add("프롬프트 템플릿 파일로 관리");
            strengths.Add("프롬프트 버전 관리됨");
        }

        foreach (var file in context.SourceFiles.Where(f => f.Extension == ".cs"))
        {
            var content = file.Content;

            // System prompt 사용 체크
            if (content.Contains("SystemMessage") || content.Contains("system prompt") ||
                content.Contains("\"system\"") || content.Contains("Role.System"))
            {
                hasSystemPrompt = true;
            }

            // 인라인 프롬프트 체크 (안티패턴)
            var inlinePromptCount = Regex.Matches(content, @"""[^""]{200,}""").Count;
            if (inlinePromptCount > 3)
            {
                issues.Add(CreateIssue(
                    "인라인 프롬프트 과다 사용",
                    "긴 프롬프트가 코드에 직접 포함되어 있습니다.",
                    IssueSeverity.Minor,
                    IssueCategory.AiMl,
                    filePath: file.RelativePath,
                    suggestedFix: "프롬프트를 별도 파일이나 리소스로 분리하세요."
                ));
                break;
            }

            // Prompt Injection 방어 체크
            if (content.Contains("sanitize") || content.Contains("escape") ||
                content.Contains("Prompt Injection") || content.Contains("validate input"))
            {
                strengths.Add("프롬프트 인젝션 방어 구현");
            }
        }

        if (hasSystemPrompt)
        {
            strengths.Add("System Prompt로 모델 행동 제어");
        }

        // 프롬프트 테스트 체크
        var hasPromptTests = context.TestFiles.Any(f =>
            f.Contains("Prompt") || f.Contains("LLM") || f.Contains("AI"));

        if (hasPromptTests)
        {
            strengths.Add("프롬프트/LLM 통합 테스트 존재");
        }
        else
        {
            issues.Add(CreateIssue(
                "LLM 통합 테스트 없음",
                "프롬프트 변경 시 회귀를 감지할 테스트가 없습니다.",
                IssueSeverity.Minor,
                IssueCategory.AiMl,
                suggestedFix: "주요 프롬프트에 대한 통합 테스트를 추가하세요."
            ));
        }
    }

    private void AnalyzeCostManagement(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var hasTokenTracking = false;
        var hasBudgetLimit = false;
        var hasCaching = false;

        foreach (var file in context.SourceFiles.Where(f => f.Extension == ".cs"))
        {
            var content = file.Content;

            // 토큰 추적 체크
            if (content.Contains("token") && (content.Contains("count") || content.Contains("usage")))
            {
                hasTokenTracking = true;
            }

            // 예산 제한 체크
            if (content.Contains("budget") || content.Contains("maxTokens") || content.Contains("MaxTokens"))
            {
                hasBudgetLimit = true;
            }

            // 응답 캐싱 체크
            if (content.Contains("cache") && (content.Contains("llm") || content.Contains("completion")))
            {
                hasCaching = true;
            }
        }

        if (hasTokenTracking)
        {
            strengths.Add("토큰 사용량 추적");
        }
        else
        {
            issues.Add(CreateIssue(
                "토큰 사용량 추적 없음",
                "LLM API 비용을 모니터링할 수 없습니다.",
                IssueSeverity.Minor,
                IssueCategory.AiMl,
                suggestedFix: "API 응답에서 usage.total_tokens를 로깅하세요."
            ));
        }

        if (hasBudgetLimit)
        {
            strengths.Add("토큰/비용 제한 설정");
        }

        if (hasCaching)
        {
            strengths.Add("LLM 응답 캐싱으로 비용 절감");
        }
    }

    private void AnalyzeOutputValidation(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var hasSchemaValidation = false;
        var hasJsonParsing = false;

        foreach (var file in context.SourceFiles.Where(f => f.Extension == ".cs"))
        {
            var content = file.Content;

            // JSON 스키마 검증 체크
            if (content.Contains("JsonSchema") || content.Contains("ValidateJson"))
            {
                hasSchemaValidation = true;
            }

            // JSON 파싱 (LLM 출력용)
            if (content.Contains("JsonSerializer.Deserialize") &&
                (content.Contains("completion") || content.Contains("response")))
            {
                hasJsonParsing = true;
            }

            // Structured Output 사용 체크
            if (content.Contains("response_format") || content.Contains("ResponseFormat"))
            {
                strengths.Add("Structured Output (JSON mode) 사용");
            }

            // 환각 감지 체크
            if (content.Contains("hallucination") || content.Contains("fact check") ||
                content.Contains("ground truth"))
            {
                strengths.Add("환각(Hallucination) 감지 구현");
            }
        }

        if (hasSchemaValidation)
        {
            strengths.Add("LLM 출력 스키마 검증");
        }
        else if (hasJsonParsing)
        {
            issues.Add(CreateIssue(
                "LLM 출력 검증 없음",
                "LLM 출력을 파싱하지만 스키마 검증이 없습니다.",
                IssueSeverity.Minor,
                IssueCategory.AiMl,
                suggestedFix: "출력 JSON 스키마를 정의하고 검증하세요."
            ));
        }
    }

    private void AnalyzeRagArchitecture(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        var hasVectorDb = false;
        var hasEmbedding = false;
        var hasChunking = false;

        // 벡터 DB 의존성 체크
        var vectorDbDeps = new[] { "Pinecone", "Qdrant", "Weaviate", "Milvus", "ChromaDB", "Faiss" };
        foreach (var dep in context.Metadata.Dependencies)
        {
            if (vectorDbDeps.Any(v => dep.Name.Contains(v, StringComparison.OrdinalIgnoreCase)))
            {
                hasVectorDb = true;
                strengths.Add($"벡터 DB ({dep.Name}) 사용");
                break;
            }
        }

        foreach (var file in context.SourceFiles.Where(f => f.Extension == ".cs"))
        {
            var content = file.Content;

            // 임베딩 사용 체크
            if (content.Contains("Embedding") || content.Contains("embed") ||
                content.Contains("text-embedding"))
            {
                hasEmbedding = true;
            }

            // 청킹 전략 체크
            if (content.Contains("chunk") || content.Contains("Chunk") ||
                content.Contains("split") && content.Contains("document"))
            {
                hasChunking = true;
            }

            // 시맨틱 검색 체크
            if (content.Contains("SemanticSearch") || content.Contains("similarity"))
            {
                strengths.Add("시맨틱 검색 구현");
            }
        }

        if (hasEmbedding)
        {
            strengths.Add("텍스트 임베딩 사용");
        }

        if (hasChunking)
        {
            strengths.Add("문서 청킹 전략 구현");
        }

        if (hasVectorDb && hasEmbedding)
        {
            strengths.Add("RAG 아키텍처 구현됨");
        }
    }

    private void AnalyzeStreaming(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        foreach (var file in context.SourceFiles.Where(f => f.Extension == ".cs"))
        {
            var content = file.Content;

            // 스트리밍 응답 체크
            if (content.Contains("IAsyncEnumerable") || content.Contains("StreamAsync") ||
                content.Contains("stream: true") || content.Contains("StreamCompletion"))
            {
                strengths.Add("LLM 스트리밍 응답 지원");
                break;
            }
        }
    }

    private void AnalyzeFallbackStrategy(AnalysisContext context, List<Issue> issues, List<string> strengths)
    {
        foreach (var file in context.SourceFiles.Where(f => f.Extension == ".cs"))
        {
            var content = file.Content;

            // 폴백 전략 체크
            if (content.Contains("fallback") || content.Contains("Fallback") ||
                (content.Contains("try") && content.Contains("catch") &&
                 (content.Contains("OpenAI") || content.Contains("Claude"))))
            {
                strengths.Add("LLM API 폴백 전략 구현");
                break;
            }

            // 타임아웃 체크
            if (content.Contains("Timeout") && (content.Contains("LLM") || content.Contains("OpenAI")))
            {
                strengths.Add("LLM 요청 타임아웃 설정");
            }
        }
    }
}
