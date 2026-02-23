# LaboMax

**LaboMax** is a Windows-first autonomous work automation platform that combines a DAG workflow engine, multi-LLM routing, and a sandboxed plugin system.

## Key Features

- **Multi-LLM Gateway** with routing, fallback, and prompt cache
- **DAG Workflow Engine** for parallel step execution
- **Zero-Trust Security** with audit logging and safety budgets
- **Plugin Host** with out-of-process execution and named pipe IPC
- **Observability** via OpenTelemetry tracing and metrics
- **RAG Store** backed by SQLite for local document search

## Architecture (High-Level)

- `LaboMax.Core` – Windows service (orchestration, LLM, security, workflow)
- `LaboMax.Worker` – background worker service
- `LaboMax.Plugins.Host` – sandboxed plugin host
- `LaboMax.Plugins.*` – bundled plugins (Browser, Slack, FileSystem, Media, OSControl, Asana)
- `LaboMax.UI` – WinUI 3 desktop client
- `LaboMax.Shared` / `LaboMax.SDK` – shared models + plugin SDK

## Quick Start

```powershell
# Build solution
$env:MSBuildEnableWorkloadResolver = "false"
dotnet build LaboMax.sln

# Run Core service
$env:MSBuildEnableWorkloadResolver = "false"
dotnet run --project src/LaboMax.Core

# Run UI (separate terminal)
$env:MSBuildEnableWorkloadResolver = "false"
dotnet run --project src/LaboMax.UI
```

## Testing

```powershell
# Unit + Integration + Chaos + Load (k6)
./scripts/run-tests.ps1

# WinUI E2E (UI Automation)
$env:LABOMAX_UI_E2E = "1"
# optional override for UI exe path
$env:LABOMAX_UI_EXE = "C:\path\to\LaboMax.UI.exe"
./scripts/run-tests.ps1 -Type E2E
```

## Configuration

Environment variables (prefix `LABOMAX_`):

```bash
# LLM Providers
LABOMAX_OPENAI_API_KEY=sk-...
LABOMAX_ANTHROPIC_API_KEY=sk-ant-...
LABOMAX_OLLAMA_BASE_URL=http://localhost:11434

# Database
LABOMAX_DB_PATH=./data/labomax.db

# Security
LABOMAX_ZERO_TRUST_ENABLED=true
```

## Development Notes

- WinUI 3 build requires **Windows App SDK** and **Windows SDK 10.0.19041+**.
- Use `scripts/build.ps1` and `scripts/run-tests.ps1` for standardized workflows.

## License

MIT License - see `LICENSE`.
