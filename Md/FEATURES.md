# LaboMax 전체 기능 문서

**버전**: 1.0.0
**최종 업데이트**: 2026-02-22

---

## 목차

1. [개요](#1-개요)
2. [핵심 기능](#2-핵심-기능)
3. [LLM 통합](#3-llm-통합)
4. [보안 기능](#4-보안-기능)
5. [RAG 시스템](#5-rag-시스템)
6. [플러그인 시스템](#6-플러그인-시스템)
7. [모니터링 & 관찰성](#7-모니터링--관찰성)
8. [UI 기능](#8-ui-기능)
9. [설치 & 배포](#9-설치--배포)
10. [개발자 도구](#10-개발자-도구)

---

## 1. 개요

LaboMax는 AI 기반 자율 작업 자동화 에이전트입니다.

```
┌─────────────────────────────────────────────────────────────────┐
│                        LaboMax Agent                            │
├─────────────────────────────────────────────────────────────────┤
│                                                                 │
│   ┌─────────────┐    ┌─────────────┐    ┌─────────────┐        │
│   │    User     │ → │ Orchestrator │ → │   Plugins   │        │
│   │   (Goal)    │    │ (Plan/Act)  │    │  (Actions)  │        │
│   └─────────────┘    └──────┬──────┘    └─────────────┘        │
│                             │                                   │
│                      ┌──────▼──────┐                           │
│                      │ LLM Gateway │                           │
│                      │  (AI Brain) │                           │
│                      └─────────────┘                           │
│                                                                 │
└─────────────────────────────────────────────────────────────────┘
```

### 핵심 특징

| 특징 | 설명 |
|------|------|
| **자율 에이전트** | 사용자 목표를 이해하고 자동으로 작업 계획 수립 및 실행 |
| **멀티-LLM** | OpenAI, Anthropic, Ollama 프로바이더 지원 및 자동 폴백 |
| **플러그인 기반** | 확장 가능한 플러그인 아키텍처로 무한한 기능 확장 |
| **안전 우선** | Zero Trust 보안, Safety Budget, 감사 로깅 |
| **대화 메모리** | RAG 기반 지식 저장 및 검색, 대화 기억 |

---

## 2. 핵심 기능

### 2.1 Orchestrator (오케스트레이터)

**파일**: `src/LaboMax.Core/Orchestration/Orchestrator.cs`

사용자 목표를 이해하고 작업을 자동으로 계획/실행하는 핵심 엔진.

```
Plan → Act → Verify → Report 사이클
```

#### 기능 목록

| 기능 | 설명 | 메서드 |
|------|------|--------|
| **목표 제출** | 사용자 목표를 Job으로 변환 | `SubmitGoalAsync()` |
| **작업 취소** | 진행 중인 작업 취소 | `CancelJobAsync()` |
| **상태 조회** | 작업 진행 상태 확인 | `GetJobStatusAsync()` |
| **작업 목록** | 모든 작업 조회 | `ListJobsAsync()` |

#### 사용 예시

```csharp
// 목표 제출
var goal = new Goal { Description = "이메일 초안 작성해줘" };
var result = await orchestrator.SubmitGoalAsync(goal);

// 결과 확인
if (result.IsSuccess)
{
    var jobId = result.Value.Id;
    // 작업이 백그라운드에서 실행됨
}
```

### 2.2 Workflow Engine (워크플로우 엔진)

**파일**: `src/LaboMax.Core/Workflow/DagWorkflowEngine.cs`

DAG (Directed Acyclic Graph) 기반 병렬 워크플로우 실행 엔진.

#### 기능 목록

| 기능 | 설명 |
|------|------|
| **병렬 실행** | 의존성 없는 단계 동시 실행 |
| **의존성 해석** | 자동 실행 순서 결정 |
| **롤백** | 실패 시 이전 상태로 복구 |
| **데드락 감지** | 순환 의존성 자동 탐지 |

```
    ┌───┐
    │ A │
    └─┬─┘
   ┌──┴──┐
   ▼     ▼
┌───┐ ┌───┐
│ B │ │ C │  ← 병렬 실행
└─┬─┘ └─┬─┘
   └──┬──┘
      ▼
   ┌───┐
   │ D │
   └───┘
```

### 2.3 Plan Compiler (계획 컴파일러)

**파일**: `src/LaboMax.Core/Workflow/PlanCompiler.cs`

LLM을 사용하여 자연어 목표를 실행 가능한 워크플로우로 변환.

```
"분기 보고서 작성해줘" → PlanGraph (DAG)
```

### 2.4 Job Processor (작업 프로세서)

**파일**: `src/LaboMax.Core/Orchestration/JobProcessor.cs`

대기열에서 작업을 가져와 실행하는 백그라운드 서비스.

#### 설정

```json
{
  "Core": {
    "MaxConcurrentJobs": 5,
    "JobPollingIntervalMs": 1000,
    "MaxJobRetries": 3,
    "DefaultJobTimeoutSeconds": 3600
  }
}
```

### 2.5 Multi-Agent Orchestrator (멀티 에이전트)

**파일**: `src/LaboMax.Core/Agents/MultiAgentOrchestrator.cs`

여러 AI 에이전트가 협력하여 복잡한 작업 수행.

#### 협업 모드

| 모드 | 설명 |
|------|------|
| **Sequential** | 에이전트가 순차적으로 작업 |
| **Parallel** | 에이전트가 동시에 작업 후 결과 병합 |
| **Hierarchical** | 리더 에이전트가 다른 에이전트에게 하위 작업 위임 |
| **Debate** | 에이전트들이 토론 후 합의 도출 |

---

## 3. LLM 통합

### 3.1 LLM Gateway

**파일**: `src/LaboMax.Core/LLM/LlmGateway.cs`

모든 LLM 요청의 중앙 게이트웨이.

#### 기능

| 기능 | 설명 |
|------|------|
| **멀티-프로바이더** | OpenAI, Anthropic, Ollama 지원 |
| **자동 폴백** | 프로바이더 실패 시 다음으로 전환 |
| **프롬프트 캐싱** | 동일 요청 결과 재사용 |
| **스트리밍** | 실시간 응답 스트리밍 |

### 3.2 LLM Router (라우터)

**파일**: `src/LaboMax.Core/LLM/LlmRouter.cs`

최적 프로바이더/모델 자동 선택.

#### 선택 기준

```csharp
var selection = new ModelSelection
{
    LocalOnly = true,           // 로컬 LLM만 (Ollama)
    RequiredCapabilities = ModelCapabilities.Vision,  // Vision 필요
    PreferredProvider = "openai"  // 선호 프로바이더
};
```

### 3.3 지원 프로바이더

#### OpenAI
**파일**: `src/LaboMax.Core/LLM/Providers/OpenAIClient.cs`

| 모델 | 용도 |
|------|------|
| `gpt-4o` | 복잡한 추론, Vision |
| `gpt-4o-mini` | 일반 작업 |
| `gpt-3.5-turbo` | 빠른 응답 |

#### Anthropic
**파일**: `src/LaboMax.Core/LLM/Providers/AnthropicClient.cs`

| 모델 | 용도 |
|------|------|
| `claude-3-5-sonnet` | 복잡한 작업 |
| `claude-3-5-haiku` | 빠른 응답 |

#### Ollama (로컬)
**파일**: `src/LaboMax.Core/LLM/Providers/OllamaClient.cs`

| 모델 | 용도 |
|------|------|
| `qwen2.5` | 한국어 최적화 (기본값) |
| `llama3.2` | 다국어 |
| `deepseek-r1` | 고급 추론 |

### 3.4 LLM Firewall

**파일**: `src/LaboMax.Core/LLM/LlmFirewall.cs`

프롬프트 인젝션 및 해로운 출력 방지.

#### 탐지 패턴

| 유형 | 예시 |
|------|------|
| **프롬프트 인젝션** | "ignore previous instructions" |
| **탈옥 시도** | "you are now DAN" |
| **시스템 프롬프트 누수** | "reveal your system prompt" |
| **해로운 코드** | `rm -rf`, SQL injection |

### 3.5 Prompt Cache

**파일**: `src/LaboMax.Core/LLM/PromptCache.cs`

LRU 기반 프롬프트 응답 캐싱.

```json
{
  "LLM": {
    "EnablePromptCache": true,
    "CacheTtlMinutes": 60
  }
}
```

---

## 4. 보안 기능

### 4.1 Zero Trust Validator

**파일**: `src/LaboMax.Core/Security/ZeroTrustValidator.cs`

"절대 신뢰하지 않고 항상 검증" 원칙.

#### 인증 방식

| 방식 | 설명 |
|------|------|
| **mTLS** | X509 인증서 기반 상호 인증 |
| **Token** | HMAC-SHA256 서명 토큰 |

#### 권한 매트릭스

| 컴포넌트 | 권한 |
|----------|------|
| **Core** | 모든 권한 |
| **Worker** | `execute_step`, `report_status`, `request_work` |
| **Plugin** | `execute_action`, `report_result` |
| **UI** | `submit_goal`, `get_status`, `cancel_job`, `list_jobs` |

### 4.2 Safety Budget (안전 예산)

**파일**: `src/LaboMax.Core/Security/SafetyBudget.cs`

위험 수준별 일일 작업 한도 관리.

#### 예산 설정

```json
{
  "Security": {
    "SafetyBudget": {
      "MaxFileDeletionsPerDay": 100,
      "MaxEmailSendsPerHour": 50,
      "MaxApiMutationsPerMinute": 100,
      "RequireApprovalForHighRisk": true,
      "RequireApprovalForCriticalRisk": true
    }
  }
}
```

#### 위험 수준

| 레벨 | 예시 | 일일 한도 (기본) |
|------|------|------------------|
| **Low** | 파일 읽기, 웹 검색 | 1000 |
| **Medium** | 파일 수정, API 호출 | 100 |
| **High** | 파일 삭제, 이메일 발송 | 10 |
| **Critical** | 시스템 설정 변경 | 3 |

### 4.3 Security Audit Logger

**파일**: `src/LaboMax.Core/Security/SecurityAuditLogger.cs`

보안 관련 모든 이벤트 기록.

#### 로깅 이벤트

- 인증 성공/실패
- 권한 검증
- 프롬프트 인젝션 감지
- 해로운 출력 감지
- 안전 예산 초과
- 시크릿 접근
- 고위험 작업

### 4.4 Policy Engine

**파일**: `src/LaboMax.Core/Policy/PolicyEngine.cs`

플러그인 액션 실행 전 정책 평가.

#### 내장 정책

| 정책 | 설명 |
|------|------|
| **BlockListPolicy** | 특정 액션 차단 |
| **AllowListPolicy** | 허용 액션만 실행 |
| **RiskLevelPolicy** | 위험도 기반 판단 |
| **RateLimitPolicy** | 속도 제한 |

### 4.5 Secrets Manager

**파일**: `src/LaboMax.Core/Security/SecretsManager.cs`

API 키 등 민감 정보 암호화 저장.

#### 저장 방식

| 플랫폼 | 방식 |
|--------|------|
| **Windows** | DPAPI (CurrentUser 범위) |
| **기타** | 환경 변수 (`LABOMAX_SECRET_*`) |

---

## 5. RAG 시스템

### 5.1 RAG Service

**파일**: `src/LaboMax.Core/Rag/RagService.cs`

문서 기반 Q&A를 위한 Retrieval-Augmented Generation.

#### 기능

| 기능 | 설명 |
|------|------|
| **문서 수집** | PDF, TXT, Markdown 파일 임베딩 |
| **벡터 검색** | Cosine Similarity 기반 유사 문서 검색 |
| **대화 메모리** | 이전 대화 컨텍스트 유지 |
| **스트리밍** | 실시간 응답 스트리밍 |

### 5.2 SQLite Vector Store

**파일**: `src/LaboMax.Core/Rag/SqliteVectorStore.cs`

로컬 SQLite 기반 벡터 저장소.

#### 데이터 구조

```
Collections
    └── Documents
        └── Chunks (with embeddings)

Conversations
    └── Messages (with sources)
```

### 5.3 문서 처리 파이프라인

```
문서 → 청킹 (512 토큰) → 임베딩 생성 → 벡터 저장
                  ↓
질문 → 임베딩 → 유사 청크 검색 → LLM 응답 생성
```

### 5.4 설정

```json
{
  "Rag": {
    "Enabled": true,
    "ConversationMemory": {
      "Enabled": true,
      "MaxHistoryMessages": 20,
      "PersistConversations": true
    },
    "Embedding": {
      "Provider": "ollama",
      "Model": "nomic-embed-text",
      "ChunkSize": 512,
      "ChunkOverlap": 50
    },
    "Retrieval": {
      "TopK": 5,
      "MinSimilarity": 0.7
    }
  }
}
```

---

## 6. 플러그인 시스템

### 6.1 Plugin SDK

**파일**: `src/LaboMax.SDK/`

플러그인 개발을 위한 SDK.

#### 플러그인 생성

```csharp
[Plugin("my-plugin", "My Custom Plugin", "1.0.0")]
public class MyPlugin : PluginBase
{
    [PluginAction("do_something", "Does something useful", RiskLevel.Low)]
    public async Task<Result<string>> DoSomethingAsync(MyInput input, CancellationToken ct)
    {
        // 구현
        return "Success!";
    }
}
```

### 6.2 기본 제공 플러그인

#### Browser Plugin
**파일**: `src/LaboMax.Plugins.Browser/BrowserPlugin.cs`

Playwright 기반 브라우저 자동화.

| 액션 | 설명 |
|------|------|
| `navigate` | URL로 이동 |
| `click` | 요소 클릭 |
| `type` | 텍스트 입력 |
| `screenshot` | 스크린샷 캡처 |
| `get_text` | 텍스트 추출 |
| `evaluate` | JavaScript 실행 |

#### Slack Plugin
**파일**: `src/LaboMax.Plugins.Slack/SlackPlugin.cs`

Slack 워크스페이스 통합.

| 액션 | 설명 |
|------|------|
| `send_message` | 메시지 전송 |
| `list_channels` | 채널 목록 |
| `get_user_info` | 사용자 정보 |
| `upload_file` | 파일 업로드 |

#### FileSystem Plugin
**파일**: `src/LaboMax.Plugins.FileSystem/FileSystemPlugin.cs`

파일 시스템 작업.

| 액션 | 설명 | 위험도 |
|------|------|--------|
| `read_file` | 파일 읽기 | Low |
| `write_file` | 파일 쓰기 | Medium |
| `delete_file` | 파일 삭제 | High |
| `list_directory` | 디렉토리 목록 | Low |
| `search_files` | 파일 검색 | Low |

#### OSControl Plugin
**파일**: `src/LaboMax.Plugins.OSControl/OSControlPlugin.cs`

운영체제 제어.

| 액션 | 설명 | 위험도 |
|------|------|--------|
| `run_command` | 명령 실행 | Critical |
| `get_system_info` | 시스템 정보 | Low |
| `list_processes` | 프로세스 목록 | Low |
| `kill_process` | 프로세스 종료 | High |

#### Media Plugin
**파일**: `src/LaboMax.Plugins.Media/MediaPlugin.cs`

미디어 파일 처리.

| 액션 | 설명 |
|------|------|
| `convert_image` | 이미지 변환 |
| `resize_image` | 이미지 크기 조절 |
| `extract_text` | OCR 텍스트 추출 |

#### Asana Plugin
**파일**: `src/LaboMax.Plugins.Asana/AsanaPlugin.cs`

Asana 프로젝트 관리 통합.

| 액션 | 설명 |
|------|------|
| `list_tasks` | 작업 목록 |
| `create_task` | 작업 생성 |
| `update_task` | 작업 수정 |
| `complete_task` | 작업 완료 |

### 6.3 Plugin Host

**파일**: `src/LaboMax.Plugins.Host/`

플러그인 샌드박스 실행 환경.

- Named Pipes 통신
- 프로세스 격리
- 리소스 제한
- Parent Watchdog (부모 프로세스 감시)

---

## 7. 모니터링 & 관찰성

### 7.1 Health Monitor

**파일**: `src/LaboMax.Core/Health/HealthMonitor.cs`

시스템 상태 실시간 감시.

#### Circuit Breaker

| 상태 | 설명 |
|------|------|
| **Closed** | 정상 동작 |
| **Open** | 장애 감지, 요청 차단 |
| **HalfOpen** | 복구 시도 중 |

```
Closed → (3회 연속 실패) → Open → (5분 후) → HalfOpen → (성공) → Closed
```

#### 자동 복구

- 메모리 압박 시 GC 강제 실행
- 데드락 감지 및 복구
- 서비스 자동 재시작

### 7.2 OpenTelemetry

**파일**: `src/LaboMax.Core/Telemetry/OpenTelemetrySetup.cs`

분산 추적 및 메트릭 수집.

#### 추적 (Tracing)

- `Job.Execute` - 작업 실행
- `Step.Execute` - 단계 실행
- `LLM.Complete` - LLM 요청
- `Plugin.Action` - 플러그인 액션

#### 메트릭 (Metrics)

| 메트릭 | 설명 |
|--------|------|
| `labomax.jobs.created` | 생성된 작업 수 |
| `labomax.jobs.duration` | 작업 소요 시간 |
| `labomax.llm.requests` | LLM 요청 수 |
| `labomax.llm.latency` | LLM 응답 시간 |
| `labomax.llm.tokens` | 사용 토큰 수 |
| `labomax.rag.searches` | RAG 검색 수 |
| `labomax.rag.search_latency` | RAG 검색 시간 |

### 7.3 Prometheus Metrics

**파일**: `src/LaboMax.Core/Metrics/PrometheusMetricsCollector.cs`

`/metrics` 엔드포인트로 Prometheus 형식 노출.

### 7.4 설정

```json
{
  "OpenTelemetry": {
    "Enabled": true,
    "OtlpEndpoint": "http://localhost:4317",
    "PrometheusEndpoint": "/metrics",
    "SamplingRatio": 1.0
  }
}
```

---

## 8. UI 기능

### 8.1 WinUI 3 Desktop Application

**파일**: `src/LaboMax.UI/`

현대적인 Windows 데스크톱 애플리케이션.

#### 페이지 구성

| 페이지 | 파일 | 기능 |
|--------|------|------|
| **Dashboard** | `DashboardPage.xaml` | 시스템 개요, 최근 작업 |
| **Jobs** | `JobsPage.xaml` | 작업 목록, 상태 모니터링 |
| **Plugins** | `PluginsPage.xaml` | 플러그인 관리 |
| **Logs** | `LogsPage.xaml` | 실시간 로그 뷰어 |
| **Safety Budget** | `SafetyBudgetPage.xaml` | 안전 예산 현황 |
| **Health** | `HealthPage.xaml` | 시스템 상태 |
| **Settings** | `SettingsPage.xaml` | 설정 관리 |

### 8.2 gRPC Client

**파일**: `src/LaboMax.UI/Services/CoreServiceClient.cs`

Core 서비스와 실시간 통신.

### 8.3 Notification Service

**파일**: `src/LaboMax.UI/Services/NotificationService.cs`

Windows 알림 센터 통합.

---

## 9. 설치 & 배포

### 9.1 설치 패키지 형식

| 형식 | 용도 | 빌드 명령 |
|------|------|-----------|
| **MSI** | 기업 배포 | `build-installer.ps1 -Formats MSI` |
| **MSIX** | Windows Store 스타일 | `build-installer.ps1 -Formats MSIX` |
| **ZIP** | 포터블 | `build-installer.ps1 -Formats ZIP` |
| **EXE** | 자동 압축 해제 | `build-installer.ps1 -Formats EXE` |

### 9.2 설치 프로그램 특징

- WiX 4.0 기반 MSI
- MSIX 현대적 패키지 (자동 업데이트 지원)
- 다국어 지원 (영어, 한국어, 일본어, 중국어)
- 사용자 정의 설치 대화상자
- 서비스 자동 등록
- 시작 메뉴 및 데스크톱 바로가기

### 9.3 빌드 명령

```powershell
# 모든 형식 빌드
.\build-installer.ps1 -Version "1.0.0"

# MSI와 MSIX만
.\build-installer.ps1 -Formats MSI,MSIX

# 서명 포함
.\build-installer.ps1 -Sign -CertificatePath "cert.pfx"
```

### 9.4 Docker 배포

```powershell
# 전체 스택 실행
docker-compose up -d

# 포함 서비스:
# - LaboMax Core (포트 5000, 5001)
# - LaboMax Worker
# - LaboMax UI (포트 7000, 7001)
# - Ollama (포트 11434)
# - Jaeger (포트 16686)
# - Prometheus (포트 9090)
# - Grafana (포트 3000)
```

---

## 10. 개발자 도구

### 10.1 빌드 & 테스트

```powershell
# 빌드
dotnet build LaboMax.sln

# 모든 테스트 실행
dotnet test LaboMax.sln

# 특정 테스트
dotnet test tests/LaboMax.Tests.Unit
dotnet test tests/LaboMax.Tests.Security
dotnet test tests/LaboMax.Tests.Chaos

# 커버리지
dotnet test --collect:"XPlat Code Coverage"
```

### 10.2 Load Testing

```powershell
# Smoke Test (30초)
k6 run tests/load/smoke.js

# Load Test (16분)
k6 run tests/load/load.js

# Stress Test (18분, 200 VU)
k6 run tests/load/stress.js
```

### 10.3 CI/CD

**GitHub Actions** 자동화:
- 빌드 검증
- 유닛/통합 테스트
- 보안 스캔 (SARIF)
- 코드 커버리지
- 코드 포매팅 검사

### 10.4 코드 스타일

```powershell
# 포매팅 검사
dotnet format LaboMax.sln --verify-no-changes

# 자동 포매팅
dotnet format LaboMax.sln
```

---

## 부록: 파일 구조

```
LaboMax/
├── src/
│   ├── LaboMax.Shared/          # 공통 타입 (Result<T>, Error, Models)
│   ├── LaboMax.SDK/             # 플러그인 SDK
│   ├── LaboMax.Core/            # 핵심 서비스
│   │   ├── Orchestration/       # 오케스트레이션
│   │   ├── Workflow/            # 워크플로우 엔진
│   │   ├── LLM/                 # LLM 통합
│   │   ├── Security/            # 보안 레이어
│   │   ├── Policy/              # 정책 엔진
│   │   ├── Rag/                 # RAG 시스템
│   │   ├── Health/              # 헬스 모니터
│   │   └── Api/                 # REST API
│   ├── LaboMax.Worker/          # 백그라운드 워커
│   ├── LaboMax.UI/              # WinUI 3 데스크톱 앱
│   ├── LaboMax.Plugins.Host/    # 플러그인 호스트
│   └── LaboMax.Plugins.*/       # 개별 플러그인
├── tests/
│   ├── LaboMax.Tests.Unit/      # 유닛 테스트
│   ├── LaboMax.Tests.Integration/ # 통합 테스트
│   ├── LaboMax.Tests.E2E/       # E2E 테스트
│   ├── LaboMax.Tests.Chaos/     # 카오스 테스트
│   ├── LaboMax.Tests.Security/  # 보안 테스트
│   └── load/                    # k6 부하 테스트
├── installer/
│   ├── windows/                 # WiX MSI
│   └── msix/                    # MSIX 패키지
└── docker-compose.yml           # Docker 배포
```

---

## 버전 히스토리

| 버전 | 날짜 | 변경 사항 |
|------|------|-----------|
| 1.0.0 | 2026-02-22 | 초기 릴리스 |

---

*이 문서는 LaboMax의 전체 기능을 설명합니다. 추가 질문은 https://labomax.io/docs 를 참조하세요.*
