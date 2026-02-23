# Labomaxx Quick Start Guide

> by Pedro

Windows 자율 작업 자동화 에이전트를 빠르게 시작하는 방법입니다.

## 필수 요구사항

- **Windows 10/11** (x64)
- **.NET 8 SDK** - [다운로드](https://dotnet.microsoft.com/download/dotnet/8.0)
- **Ollama** (로컬 LLM) - [설치](https://ollama.com/download)

## 1. 프로젝트 실행 (개발 모드)

### 방법 A: 소스에서 직접 실행

```powershell
# 1. 프로젝트 폴더로 이동
cd C:\Users\Hun\Desktop\Labomaax

# 2. 빌드
dotnet build LaboMax.sln

# 3. Core 서버 실행 (터미널 1)
dotnet run --project src/LaboMax.Core

# 4. CLI 사용 (터미널 2)
dotnet run --project src/LaboMax.CLI -- run "README 파일 작성해줘"

# 또는 채팅 모드
dotnet run --project src/LaboMax.CLI -- chat
```

### 방법 B: Docker Compose (권장)

```powershell
# Docker Desktop 필요
docker-compose up -d

# 서비스 확인:
# - Core API: http://localhost:5000
# - Ollama: http://localhost:11434
# - Grafana: http://localhost:3000
# - Prometheus: http://localhost:9090
# - Jaeger: http://localhost:16686
```

## 2. Ollama LLM 설정

```powershell
# Ollama 설치 후 모델 다운로드
ollama pull qwen2.5        # 기본 모델 (한국어 최적화)
ollama pull nomic-embed-text  # RAG 임베딩용

# Ollama 서버 확인
curl http://localhost:11434/api/tags
```

## 3. CLI 사용법

```powershell
# 도움말
labomax --help

# 자율 에이전트 모드 (목표 지정)
labomax run "프로젝트 README.md 작성해줘"

# 드라이런 (실행 없이 계획만 확인)
labomax run "테스트 코드 작성" --dry-run

# 대화형 채팅 모드
labomax chat

# 위험 작업 자동 승인 (주의!)
labomax run "보안 취약점 수정" --auto-approve

# 최대 단계 수 제한
labomax run "리팩토링 수행" --max-steps 10
```

## 4. API 엔드포인트

Core 서버가 실행되면:

| 엔드포인트 | 설명 |
|-----------|------|
| `GET /health` | 헬스 체크 |
| `GET /api/dashboard/overview` | 대시보드 개요 |
| `GET /api/dashboard/jobs` | 작업 목록 |
| `GET /api/dashboard/costs` | 비용 통계 |
| `POST /api/jobs` | 작업 생성 |

## 5. 플러그인 목록

| 플러그인 | 기능 |
|---------|------|
| FileSystem | 파일/폴더 읽기, 쓰기, 검색 |
| Browser | Playwright 기반 웹 자동화 |
| Shell | 명령어 실행 |
| Git | 버전 관리 작업 |
| HTTP | REST API 호출 |
| Database | SQLite/PostgreSQL 쿼리 |
| Email | 이메일 전송 |
| OCR | 이미지 텍스트 추출 |
| Media | 이미지/비디오 처리 |
| Slack/Asana | 협업 도구 연동 |

## 6. 프로젝트 구조

```
Labomaax/
├── src/
│   ├── LaboMax.Core/       # 핵심 서비스 (API, LLM, 오케스트레이션)
│   ├── LaboMax.CLI/        # 커맨드라인 인터페이스
│   ├── LaboMax.UI/         # WinUI 3 데스크톱 앱
│   ├── LaboMax.Worker/     # 백그라운드 작업 처리
│   ├── LaboMax.Plugins.*/  # 플러그인들
│   ├── LaboMax.SDK/        # 플러그인 개발 SDK
│   └── LaboMax.Shared/     # 공유 타입 및 유틸리티
├── tests/                  # 테스트 (Unit, Integration, E2E, Chaos, Security)
├── web/                    # React 웹 대시보드
├── docker/                 # Docker 설정
└── docs/                   # 문서
```

## 7. 테스트 실행

```powershell
# 전체 테스트
dotnet test LaboMax.sln

# 유닛 테스트만
dotnet test tests/LaboMax.Tests.Unit

# 보안 테스트
dotnet test tests/LaboMax.Tests.Security

# 카오스 테스트 (장애 복원력)
dotnet test tests/LaboMax.Tests.Chaos
```

## 8. 문제 해결

### Core 서버 연결 실패
```powershell
# 포트 확인
netstat -an | findstr 5000

# Core 서버 수동 실행
dotnet run --project src/LaboMax.Core --urls "http://localhost:5000"
```

### Ollama 연결 실패
```powershell
# Ollama 서비스 상태 확인
ollama list

# 서비스 재시작
# Windows 서비스에서 "Ollama" 재시작
```

### 빌드 오류
```powershell
# NuGet 캐시 정리
dotnet nuget locals all --clear

# 복원 후 재빌드
dotnet restore LaboMax.sln
dotnet build LaboMax.sln
```

## 9. 설정 파일

`src/LaboMax.Core/appsettings.json`:

```json
{
  "LLM": {
    "DefaultProvider": "ollama",
    "DefaultModel": "qwen2.5",
    "Providers": {
      "ollama": {
        "BaseUrl": "http://localhost:11434",
        "IsLocal": true
      }
    }
  },
  "Rag": {
    "Enabled": true,
    "ConversationMemory": {
      "Enabled": true,
      "MaxHistoryMessages": 20
    }
  }
}
```

## 라이선스

MIT License - by Pedro
