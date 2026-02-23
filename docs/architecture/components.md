# Component Details

## LaboMax.Shared

Common contracts and core domain models used across services and plugins.

## LaboMax.SDK

Plugin SDK defining the plugin lifecycle and action contracts.

## LaboMax.Core

Windows service hosting:
- Orchestration + job processing
- DAG workflow engine
- LLM gateway + router + firewall
- Security (Zero Trust, safety budget, audit log)
- Health monitoring + circuit breakers
- Data access (SQLite)

## LaboMax.Worker

Background worker for job execution and plugin host management.

## LaboMax.Plugins.Host

Out-of-process plugin sandbox using named pipes IPC.

## LaboMax.UI

WinUI 3 desktop client with a NavigationView shell.

## Plugins

- **Browser**: Web automation using Playwright
- **Slack**: Slack API actions
- **FileSystem**: Sandbox file operations
- **Media**: Media transformations
- **OSControl**: OS-level automation
- **Asana**: Asana task/project operations
