# LaboMax Build Status

**Last Updated:** 2026-02-22

## Current Status

- Core/Worker/Plugins: Buildable with .NET 8 SDK
- UI (WinUI 3): Requires Windows App SDK + Windows SDK 10.0.19041+
- SDK: Pack on demand via `dotnet pack` or `scripts/build.ps1 -Pack`

## Notes

- If you encounter SDK workload resolver errors, set:
  - `MSBuildEnableWorkloadResolver=false`

## Quick Commands

```powershell
# Restore
$env:MSBuildEnableWorkloadResolver = "false"
dotnet restore LaboMax.sln

# Build
$env:MSBuildEnableWorkloadResolver = "false"
dotnet build LaboMax.sln

# Tests
./scripts/run-tests.ps1
```
