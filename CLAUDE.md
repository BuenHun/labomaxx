# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Build & Run Commands

```powershell
# Build (set env var if WinUI workload issues occur)
$env:MSBuildEnableWorkloadResolver = "false"
dotnet build LaboMax.sln

# Run Core service
dotnet run --project src/LaboMax.Core

# Run UI (separate terminal, requires Windows App SDK + Windows SDK 10.0.19041+)
dotnet run --project src/LaboMax.UI

# Run all tests
dotnet test LaboMax.sln

# Run specific test projects
dotnet test tests/LaboMax.Tests.Unit
dotnet test tests/LaboMax.Tests.Integration
dotnet test tests/LaboMax.Tests.E2E
dotnet test tests/LaboMax.Tests.Chaos
dotnet test tests/LaboMax.Tests.Security

# Run single test by name
dotnet test --filter "FullyQualifiedName~TestMethodName"

# Format code
dotnet format LaboMax.sln

# Check formatting (CI uses this)
dotnet format LaboMax.sln --verify-no-changes

# Publish self-contained
dotnet publish src/LaboMax.Core -c Release -r win-x64 --self-contained

# Docker (with observability stack)
docker-compose up -d
# Services: Core (:5000/:5001), Worker, UI (:7000/:7001), Ollama (:11434),
#           Jaeger (:16686), Prometheus (:9090), Grafana (:3000)
```

## Development Setup

```powershell
# Full dev environment setup (requires Admin)
.\scripts\dev-setup.ps1

# With options
.\scripts\dev-setup.ps1 -SkipOllama -SkipFFmpeg
```

This installs: .NET 8 SDK, Node.js, Playwright, FFmpeg, Ollama, k6, and Git hooks.

## QA Test Commands (Md/QA.md 기반)

```powershell
# Full test suite via script
.\scripts\run-tests.ps1

# With coverage
.\scripts\run-tests.ps1 -Type Unit -Coverage

# Specific test type
.\scripts\run-tests.ps1 -Type E2E  # requires LABOMAX_UI_E2E=1

# Full QA - 12단계 전체 테스트
dotnet test LaboMax.sln --logger "trx;LogFileName=qa-report.trx"

# Quick Test - PR 리뷰용 빠른 검증
dotnet test tests/LaboMax.Tests.Unit tests/LaboMax.Tests.Integration

# Security Test - OWASP Top 10
dotnet test tests/LaboMax.Tests.Security

# Chaos Test - 장애 복원력
dotnet test tests/LaboMax.Tests.Chaos

# Edge Case Test - 경계값 테스트
dotnet test --filter "FullyQualifiedName~EdgeCase"

# Coverage Report
dotnet test --collect:"XPlat Code Coverage" --results-directory ./coverage
reportgenerator -reports:coverage/**/coverage.cobertura.xml -targetdir:coverage/report
```

## Load Testing (k6)

```powershell
# Smoke Test - 기본 기능 검증 (30초)
k6 run tests/load/smoke.js

# Load Test - 일반 부하 테스트 (16분, 20 VU)
k6 run tests/load/load.js

# Stress Test - 극한 부하 테스트 (18분, 200 VU)
k6 run tests/load/stress.js

# 환경변수로 Base URL 설정
$env:BASE_URL="http://localhost:5000"; k6 run tests/load/load.js
```

### Load Test 임계값

| 테스트 | P95 응답시간 | 실패율 | 목표 |
|--------|-------------|--------|------|
| Smoke | < 500ms | < 1% | 기본 기능 확인 |
| Load | < 2s | < 5% | 정상 부하 처리 |
| Stress | < 10s | < 20% | 극한 상황 생존 |

## Architecture Overview

LaboMax is a Windows autonomous work automation agent with multi-LLM orchestration.

### Project Structure

- **LaboMax.Shared** - Base types: `Result<T>`, `Error`, domain models, interfaces
- **LaboMax.SDK** - Plugin development SDK: `ILaboMaxPlugin`, `IAction`, attributes
- **LaboMax.Core** - Windows service: orchestration, LLM gateway, workflow engine, security
- **LaboMax.Worker** - Headless background job processor
- **LaboMax.UI** - WinUI 3 desktop application (MVVM)
- **LaboMax.Plugins.Host** - Out-of-process sandboxed plugin runtime
- **LaboMax.Plugins.*** - Individual plugins (Slack, Browser, FileSystem, Asana, OSControl, Media)

### Core Modules (in LaboMax.Core)

| Module | Purpose |
|--------|---------|
| Orchestration | Job processing, agent loop, plan execution |
| LLM Gateway | Multi-provider (OpenAI/Anthropic/Ollama), routing, fallback, caching |
| Workflow Engine | DAG-based parallel workflow execution |
| Policy Engine | Policy evaluation, safety budget management |
| Health Monitor | Circuit breaker, self-healing |
| Security Layer | Zero Trust, DPAPI secrets, audit logging |
| **RAG Service** | Document embedding, vector search, conversation memory |

### Communication

- **UI ↔ Core**: gRPC
- **Worker ↔ Core**: gRPC
- **Core ↔ Plugin Host**: Named Pipes

### Architecture Decision Records (docs/adr/)

| ADR | Topic |
|-----|-------|
| ADR-0001 | Result<T> Monad Pattern - explicit error handling |
| ADR-0002 | Multi-LLM Gateway - provider routing and fallback |
| ADR-0003 | Plugin Sandbox - process isolation, security |
| ADR-0004 | Zero Trust Security - authentication, audit |

## LLM Configuration

### Default: Ollama Local LLM (Korean Optimized)

기본값으로 Ollama + qwen2.5 설정됨 (한국어 논리적 추론 최적화):

```powershell
# Ollama 설치 후 모델 다운로드
ollama pull qwen2.5        # 기본값 - 한국어 잘함, 논리적
ollama pull llama3.2       # 다국어 지원
ollama pull gemma2         # 가벼운 대안
ollama pull deepseek-r1    # 고급 추론
ollama pull nomic-embed-text  # RAG 임베딩용
```

appsettings.json 기본 설정:
```json
{
  "LLM": {
    "DefaultProvider": "ollama",
    "DefaultModel": "qwen2.5",
    "Providers": {
      "ollama": {
        "BaseUrl": "http://localhost:11434",
        "DefaultModel": "qwen2.5",
        "Priority": 1,
        "IsLocal": true,
        "SupportedModels": ["qwen2.5", "llama3.2", "gemma2", "deepseek-r1"]
      }
    }
  }
}
```

### LLM Router (Intelligent Routing)

LlmRouter가 capability 기반으로 최적 모델 자동 선택:

- **자동 폴백**: 프로바이더 실패 시 다음 우선순위로 자동 전환
- **헬스 체크**: 3회 연속 실패 시 5분간 해당 provider 제외
- **LocalOnly**: `ModelSelection.LocalOnly = true`로 로컬 LLM만 사용

```csharp
var selection = new ModelSelection
{
    LocalOnly = true,  // Ollama만 사용
    RequiredCapabilities = ModelCapabilities.Vision
};
```

## RAG & Conversation Memory

대화할수록 똑똑해지는 시스템 - 기본 활성화됨:

### 아키텍처

```
┌─────────────────────────────────────────────────────────┐
│                    RagService                           │
├─────────────────────────────────────────────────────────┤
│  ┌─────────────┐  ┌─────────────┐  ┌─────────────────┐  │
│  │ Collection  │  │  Document   │  │  Conversation   │  │
│  │ Management  │  │  Ingestion  │  │     Memory      │  │
│  └──────┬──────┘  └──────┬──────┘  └───────┬─────────┘  │
│         │                │                  │           │
│         └────────┬───────┴──────────────────┘           │
│                  ▼                                      │
│         ┌─────────────────┐                             │
│         │  SqliteVector   │  ← Cosine Similarity Search │
│         │     Store       │                             │
│         └─────────────────┘                             │
└─────────────────────────────────────────────────────────┘
```

### 설정 (appsettings.json)

```json
{
  "Rag": {
    "Enabled": true,
    "ConversationMemory": {
      "Enabled": true,
      "MaxHistoryMessages": 20,
      "PersistConversations": true,
      "AutoCreateCollection": true
    },
    "Embedding": {
      "Provider": "ollama",
      "Model": "nomic-embed-text"
    },
    "VectorStore": {
      "Type": "sqlite",
      "ConnectionString": "Data Source=data/vectors.db"
    }
  }
}
```

### 사용 패턴

```csharp
// 1. 컬렉션 생성 (지식 저장소)
var collection = await ragService.CreateCollectionAsync(new CreateCollectionRequest
{
    Name = "my-knowledge",
    ChunkSize = 512
});

// 2. 문서 추가 (학습)
await ragService.IngestDocumentAsync(collection.Value.Id, new IngestDocumentRequest
{
    SourceUri = "path/to/document.pdf",
    SourceType = "pdf"
});

// 3. 대화 (이전 대화 컨텍스트 자동 유지)
var conversation = await ragService.CreateConversationAsync(collection.Value.Id);
var response = await ragService.ChatAsync(conversation.Value.Id, "질문 내용");
// 다음 질문은 이전 대화 맥락을 기억함
```

### 대화 메모리 동작

- `ChatAsync` 호출 시 마지막 20개 메시지 컨텍스트로 전달
- 벡터 스토어에 모든 대화 영구 저장
- 관련 문서를 자동 검색하여 응답에 활용

## Key Patterns

### Result<T> Monad (ADR-0001)

All business logic uses `Result<T>` instead of exceptions. Never throw for expected failures:

```csharp
public async Task<Result<User>> GetUserAsync(UserId id, CancellationToken ct)
{
    var user = await _db.FindAsync(id, ct);
    if (user is null)
        return Error.NotFound("User not found");
    return user; // implicit conversion
}

// Consumer must handle
var result = await GetUserAsync(id, ct);
if (result.IsFailure)
    return result.Error; // propagate
var user = result.Value;
```

### Safety Budget System

Risk-controlled operations with daily budgets per risk level (Low/Medium/High/Critical). Request budget before executing risky operations.

### Circuit Breaker

External service failures trigger circuit open state. Check `IHealthMonitor.IsResourceAvailable()` before calls.

## Code Style

- **Naming**: PascalCase for types/methods/properties, `_camelCase` for private fields
- **Async**: Always pass `CancellationToken`, use `ConfigureAwait(false)` in library code
- **Records**: Use for immutable data (`sealed record`)
- **Null safety**: Use nullable reference types, `required` modifier

## Testing

### Test Categories

| Category | Purpose | Run Command |
|----------|---------|-------------|
| Unit | Isolated function tests | `dotnet test tests/LaboMax.Tests.Unit` |
| Integration | Module interaction | `dotnet test tests/LaboMax.Tests.Integration` |
| E2E | Full user journeys | `dotnet test tests/LaboMax.Tests.E2E` |
| Chaos | Failure resilience | `dotnet test tests/LaboMax.Tests.Chaos` |
| Security | OWASP Top 10 | `dotnet test tests/LaboMax.Tests.Security` |

### Test Naming

`MethodName_Condition_ExpectedResult`

### Coverage Requirements

- Overall: 80%+
- Security/Critical paths: 100%

## Environment Variables

```
OPENAI_API_KEY=sk-...
ANTHROPIC_API_KEY=sk-ant-...
OLLAMA_BASE_URL=http://localhost:11434
LABOMAX_ZERO_TRUST_ENABLED=true
LABOMAX_DB_PATH=./data/labomax.db
```

## Plugin Development (SDK)

```csharp
[Plugin("my-plugin", "My Plugin", "1.0.0")]
public class MyPlugin : PluginBase
{
    [PluginAction("do_action", "Description", RiskLevel.Low)]
    public async Task<Result<string>> DoActionAsync(MyInput input, CancellationToken ct)
    {
        return "Success";
    }
}
```

## Commit Convention

Follows Conventional Commits: `type(scope): description`

Types: feat, fix, docs, style, refactor, test, chore

## Prompt References (Md/ 폴더)

| 파일 | 용도 |
|------|------|
| `Md/QA.md` | 12단계 QA Fortress - 테스트 100% 통과까지 멈추지 않음 |
| `Md/CodeReviewer_CTO.md` | 실리콘밸리 수준 12단계 코드 리뷰 |
| `Md/universal_design_evaluation_prompt.md` | 100점 만점 설계서 평가 |
| `Md/Labomax_Implementation_Prompt_v1.md` | 6명의 전문가 관점 구현 가이드 |
