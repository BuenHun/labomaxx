# LaboMax CLI - Silicon Valley S-Grade Code Intelligence Tool

## 목표
통합 마크다운의 4개 프롬프트를 기반으로 OpenClaw 이상의 퍼포먼스를 내는 CLI 도구 개발

## 구현할 기능 (4개 마크다운 기반)

### 1. S-Grade Code Reviewer (`review` 명령어)
- 12단계 코드 품질 분석 (Silicon_Valley_S-Grade_Universal_Prompt_v1.0.md + CodeReviewer_CTO.md)
- 6명의 가상 전문가 관점 평가
- A+ ~ F 등급 산출

### 2. Design Evaluator (`evaluate-design` 명령어)
- 설계서 100점 만점 평가 (universal_design_evaluation_prompt.md)
- 4명의 평가위원 관점
- S/A/B/C/D 등급 산출

### 3. QA Fortress (`qa` 명령어)
- 12단계 QA 테스트 시스템 (QA.md)
- 테스트 생성, 실행, 리포트
- 100% 통과까지 자동 반복

### 4. 통합 명령어
- `full-audit`: 전체 12단계 감사
- `quick-scan`: 핵심 4단계 빠른 점검
- `security-audit`: 보안 집중 분석
- `performance-review`: 성능/확장성 분석

---

## 아키텍처

```
src/
├── LaboMax.CLI/                    # 새로 생성할 CLI 프로젝트
│   ├── Program.cs                  # 진입점
│   ├── Commands/                   # 명령어 핸들러
│   │   ├── ReviewCommand.cs        # 코드 리뷰
│   │   ├── QaCommand.cs            # QA Fortress
│   │   ├── EvaluateDesignCommand.cs# 설계서 평가
│   │   ├── AuditCommand.cs         # Full Audit
│   │   └── QuickScanCommand.cs     # Quick Scan
│   ├── Analyzers/                  # 분석 엔진
│   │   ├── StructuralAnalyzer.cs   # Phase 1: 구조 분석
│   │   ├── CodeQualityAnalyzer.cs  # Phase 2: 코드 품질
│   │   ├── PerformanceAnalyzer.cs  # Phase 3: 성능
│   │   ├── SecurityAnalyzer.cs     # Phase 4: 보안
│   │   ├── TestingAnalyzer.cs      # Phase 5: 테스트
│   │   ├── DevOpsAnalyzer.cs       # Phase 6: DevOps
│   │   ├── DxAnalyzer.cs           # Phase 7: 개발자경험
│   │   ├── ApiAnalyzer.cs          # Phase 8: API 설계
│   │   ├── DataArchAnalyzer.cs     # Phase 9: 데이터 아키텍처
│   │   ├── FrontendAnalyzer.cs     # Phase 10: 프론트엔드
│   │   ├── AiMlAnalyzer.cs         # Phase 11: AI/ML
│   │   └── StrategicAnalyzer.cs    # Phase 12: 전략 평가
│   ├── Generators/                 # 자동 생성기
│   │   ├── TestGenerator.cs        # 테스트 코드 생성
│   │   ├── FixGenerator.cs         # 수정 코드 생성
│   │   └── ReportGenerator.cs      # 리포트 생성
│   ├── Models/                     # 데이터 모델
│   │   ├── AnalysisResult.cs
│   │   ├── PhaseGrade.cs
│   │   └── Issue.cs
│   ├── Services/                   # 서비스
│   │   ├── LlmService.cs           # LLM 연동 (Ollama/OpenAI/Anthropic)
│   │   ├── FileService.cs          # 파일 분석
│   │   └── ProjectService.cs       # 프로젝트 분석
│   └── Output/                     # 출력 포맷터
│       ├── ConsoleFormatter.cs     # 터미널 출력
│       ├── MarkdownFormatter.cs    # MD 리포트
│       └── JsonFormatter.cs        # JSON 리포트
```

---

## 구현 계획

### Phase 1: CLI 프로젝트 기반 구축
1. LaboMax.CLI 프로젝트 생성 (.NET 8, Console App)
2. System.CommandLine 기반 명령어 파서 설정
3. Spectre.Console 기반 풍부한 터미널 UI
4. 기존 LaboMax.Core의 LLM Gateway 재사용

### Phase 2: 핵심 분석기 구현
1. StructuralAnalyzer - 프로젝트 구조 분석
2. CodeQualityAnalyzer - SOLID, 코드 스멜 탐지
3. SecurityAnalyzer - OWASP Top 10 취약점 검사
4. TestingAnalyzer - 테스트 커버리지, 품질 분석

### Phase 3: 명령어 구현
1. `labomax review <path>` - 코드 리뷰
2. `labomax qa <path>` - QA Fortress
3. `labomax evaluate-design <file>` - 설계서 평가
4. `labomax audit <path>` - 전체 감사

### Phase 4: LLM 통합
1. Ollama 로컬 LLM (qwen2.5) 기본 연동
2. OpenAI/Anthropic 폴백 지원
3. 프롬프트 템플릿 관리

### Phase 5: 리포트 & 자동 수정
1. 터미널 리치 출력 (표, 그래프, 색상)
2. Markdown 리포트 생성
3. 자동 수정 코드 생성 (`--fix` 옵션)

### Phase 6: 문서화
1. 워드 문서 사용법 작성
2. README 업데이트

---

## CLI 사용법 예시

```powershell
# 코드 리뷰 (12단계 전체)
labomax review . --full

# 빠른 스캔 (핵심 4단계)
labomax review . --quick

# 보안 집중 분석
labomax review . --security

# 성능 분석
labomax review . --performance

# QA Fortress (모든 테스트)
labomax qa . --full

# 테스트 생성
labomax qa . --gen-tests

# 설계서 평가
labomax evaluate-design design.md

# 전체 감사 + 자동 수정
labomax audit . --fix

# JSON 리포트 출력
labomax review . --output json --out report.json
```

---

## 의존성 패키지

```xml
<!-- CLI Framework -->
<PackageReference Include="System.CommandLine" Version="2.0.0-beta4.22272.1" />
<PackageReference Include="Spectre.Console" Version="0.49.1" />
<PackageReference Include="Spectre.Console.Cli" Version="0.49.1" />

<!-- Code Analysis -->
<PackageReference Include="Microsoft.CodeAnalysis.CSharp" Version="4.9.2" />
<PackageReference Include="Microsoft.CodeAnalysis.Workspaces.MSBuild" Version="4.9.2" />

<!-- HTTP & JSON -->
<PackageReference Include="Microsoft.Extensions.Http" Version="8.0.0" />
<PackageReference Include="System.Text.Json" Version="8.0.4" />

<!-- Document Generation -->
<PackageReference Include="DocumentFormat.OpenXml" Version="3.0.2" />
```

---

## 성공 기준

1. CLI에서 `labomax` 명령어로 모든 기능 접근 가능
2. 12단계 코드 리뷰 A+~F 등급 산출
3. QA Fortress 12단계 테스트 자동화
4. 설계서 100점 만점 평가
5. 워드 문서 사용법 자동 생성
6. OpenClaw 대비:
   - 더 빠른 분석 속도 (로컬 LLM 활용)
   - 더 상세한 리포트
   - 자동 수정 코드 생성
   - 한국어 완벽 지원
