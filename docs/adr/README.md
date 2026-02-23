# Architecture Decision Records (ADR)

## Overview

이 폴더는 LaboMax 프로젝트의 중요한 아키텍처 결정 사항을 기록합니다. ADR은 결정의 컨텍스트, 이유, 결과를 문서화하여 미래 팀원들이 이해할 수 있도록 합니다.

## ADR Index

| ID | Title | Status | Date |
|----|-------|--------|------|
| [0001](0001-result-monad-pattern.md) | Result Monad Pattern for Error Handling | Accepted | 2026-02-01 |
| [0002](0002-multi-llm-gateway.md) | Multi-LLM Gateway with Automatic Fallback | Accepted | 2026-02-05 |
| [0003](0003-plugin-sandbox-architecture.md) | Plugin Sandbox Architecture | Accepted | 2026-02-08 |
| [0004](0004-zero-trust-security.md) | Zero Trust Security Model | Accepted | 2026-02-10 |

## ADR Template

새 ADR 작성 시 다음 템플릿을 사용하세요:

```markdown
# ADR {NUMBER}: {TITLE}

## Status

**{Proposed|Accepted|Deprecated|Superseded}** - {DATE}

## Context

{결정이 필요한 배경과 문제 설명}

## Decision

{선택한 해결책 설명}

## Consequences

### Positive
- {긍정적 결과}

### Negative
- {부정적 결과}

## Alternatives Considered

{고려했던 대안들}

## References

- {참고 자료}
```

## Status Definitions

- **Proposed**: 검토 중
- **Accepted**: 승인됨, 구현 진행
- **Deprecated**: 더 이상 사용하지 않음
- **Superseded**: 다른 ADR로 대체됨

## Contributing

새 ADR 작성 시:
1. 다음 번호로 파일 생성 (예: `0005-xxx.md`)
2. 템플릿 작성
3. 이 README의 인덱스 업데이트
4. PR 생성하여 리뷰 요청
