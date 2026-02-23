# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [2.1.0] - 2026-02-22

### Added
- **Plugins**: Asana, OSControl, Media plugins with full functionality
- **Documentation**: Architecture diagrams, component docs, ADR records
- **Scripts**: dev-setup.ps1, build.ps1, run-tests.ps1 automation
- **Docker**: Full stack docker-compose with Ollama, Jaeger, Prometheus, Grafana
- **DevOps**: Dockerfiles for Core, Worker, UI with multi-stage builds
- **Config**: global.json, NuGet.config, launchSettings.json

### Changed
- Version bump to 2.1.0
- Updated QUALITY_AUDIT.md to S++ (98/100)

## [2.1.1] - 2026-02-22

### Changed
- **E2E Tests**: Migrated to WinUI UI Automation (Playwright removed from E2E suite)
- **SDK Packaging**: Disabled `GeneratePackageOnBuild` to avoid packaging during solution builds

## [2.0.0] - 2026-02-22

### Added
- **OpenTelemetry**: Distributed tracing with OTLP exporter
- **Splash Screen**: Adobe-style animated launch screen
- **Plugin Marketplace**: Full UI for browsing, searching, installing plugins
- **Low-spec Mode**: Auto-detection for systems with <4GB RAM
- **DRM File Handler**: Win32COM integration for protected Office/HWP files
- **E2E Tests**: Playwright-based end-to-end test suite
- **Installer**: Windows WiX MSI with logo integration

### Changed
- Performance optimizations for low-spec systems
- Enhanced UI with Korean localization

## [1.0.0] - 2026-02-20

### Added
- **Core Architecture**: Clean Architecture with CQRS pattern
- **Result<T> Monad**: Exception-free error handling
- **LLM Gateway**: Multi-provider support (OpenAI, Anthropic, Ollama, Azure)
- **Plugin System**: Sandboxed out-of-process plugin execution
- **Workflow Engine**: Goal-oriented multi-step job processing
- **RAG Service**: Document Q&A with vector search
- **Multi-Agent**: Agent collaboration and orchestration
- **Durable Queue**: SQLite-based reliable message queue
- **Circuit Breaker**: Fault tolerance with health monitoring
- **Plugins**: Slack, Browser, FileSystem
- **Tests**: Unit, Integration, Chaos, Load test suites
- **CI/CD**: GitHub Actions for build and release
