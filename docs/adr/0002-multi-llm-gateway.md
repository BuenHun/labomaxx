# ADR 0002: Multi-LLM Gateway with Automatic Fallback

## Status

**Accepted** - 2026-02-05

## Context

LaboMax는 LLM을 핵심 의사결정 엔진으로 사용합니다. 단일 LLM 공급자 의존은 다음 위험이 있습니다:

1. **가용성 위험**: 공급자 장애 시 전체 시스템 마비
2. **비용 최적화 불가**: 모델별 비용/성능 특성 활용 불가
3. **벤더 종속**: 특정 공급자에 대한 의존성
4. **로컬 실행 불가**: 오프라인 또는 프라이버시 요구 대응 불가

## Decision

다중 LLM 공급자를 지원하는 통합 게이트웨이를 구현합니다.

### Architecture

```
┌─────────────────────────────────────────────────────────────┐
│                      LLM Gateway                             │
├─────────────────────────────────────────────────────────────┤
│  ┌─────────────┐  ┌─────────────┐  ┌─────────────┐         │
│  │  LLM Router │  │ LLM Firewall│  │Prompt Cache │         │
│  └─────────────┘  └─────────────┘  └─────────────┘         │
│           │                                                  │
│           ▼                                                  │
│  ┌─────────────┐  ┌─────────────┐  ┌─────────────┐         │
│  │   OpenAI    │  │  Anthropic  │  │   Ollama    │         │
│  │  Provider   │  │  Provider   │  │  Provider   │         │
│  └─────────────┘  └─────────────┘  └─────────────┘         │
└─────────────────────────────────────────────────────────────┘
```

### 라우팅 전략

```csharp
public interface ILlmRouter
{
    Task<Result<(string ProviderId, string ModelId)>> SelectAsync(
        ModelSelection selection,
        CancellationToken ct);
}

public record ModelSelection
{
    public string? PreferredProvider { get; init; }
    public ModelCapability RequiredCapability { get; init; }
    public int MaxCostPerRequest { get; init; }
    public bool AllowFallback { get; init; } = true;
    public bool PreferLocal { get; init; }
}
```

### 폴백 로직

```csharp
// 우선순위 기반 폴백
providers:
  openai:     priority: 10   # 최우선
  anthropic:  priority: 20   # 2순위
  ollama:     priority: 100  # 로컬 (최후 대안)

// 실패 시 자동 폴백
try OpenAI → fail
try Anthropic → fail
try Ollama → success ✓
```

### 프롬프트 캐싱

```csharp
// 동일 프롬프트에 대한 응답 캐싱
var cacheKey = GenerateCacheKey(prompt, modelId);
var cached = await _cache.GetAsync(cacheKey, ct);
if (cached is not null)
    return cached with { FromCache = true };
```

## Consequences

### Positive

- **고가용성**: 공급자 장애에도 서비스 지속
- **비용 최적화**: 작업별 최적 모델 선택
- **유연성**: 새 공급자 쉽게 추가
- **오프라인 지원**: Ollama로 로컬 실행 가능
- **캐싱 효율**: 중복 요청 비용 절감

### Negative

- **복잡성 증가**: 다중 공급자 관리
- **응답 불일치**: 모델별 다른 응답 스타일
- **테스트 부담**: 각 공급자별 테스트 필요

## Configuration

```json
{
  "LLM": {
    "DefaultProvider": "openai",
    "DefaultModel": "gpt-4o",
    "EnablePromptCache": true,
    "CacheTtlMinutes": 60,
    "Providers": {
      "openai": {
        "Enabled": true,
        "Priority": 10,
        "RateLimitPerMinute": 60
      },
      "anthropic": {
        "Enabled": true,
        "Priority": 20
      },
      "ollama": {
        "Enabled": true,
        "Priority": 100,
        "IsLocal": true
      }
    }
  }
}
```

## References

- [OpenAI API](https://platform.openai.com/docs/)
- [Anthropic API](https://docs.anthropic.com/)
- [Ollama](https://ollama.ai/)
