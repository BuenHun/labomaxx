# LaboMax Architecture

## Overview

LaboMax is a Windows-first automation platform built around a service core, a worker, and a sandboxed plugin host. A WinUI 3 client provides a desktop UX. Shared models and a plugin SDK keep contracts stable across components.

## Component Map

- **Core** (`LaboMax.Core`)
  - Orchestration, workflow engine, LLM gateway, policy engine, security, health monitoring, data access
- **Worker** (`LaboMax.Worker`)
  - Background job processing and plugin host lifecycle
- **Plugins Host** (`LaboMax.Plugins.Host`)
  - Isolated plugin execution over named pipes
- **Plugins** (`LaboMax.Plugins.*`)
  - Browser (Playwright), Slack, FileSystem, Media, OSControl, Asana
- **UI** (`LaboMax.UI`)
  - WinUI 3 desktop application
- **Shared/SDK** (`LaboMax.Shared`, `LaboMax.SDK`)
  - Common models and plugin contracts

## Communication

- UI ↔ Core: gRPC
- Worker ↔ Core: gRPC
- Core ↔ Plugins Host: Named pipes

## Data

- SQLite (WAL mode) for durable queue and audit log

## Observability

- OpenTelemetry tracing + metrics
- Serilog structured logging
