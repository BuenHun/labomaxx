# ADR 0003: Plugin Sandbox Architecture

## Status

**Accepted** - 2026-02-08

## Context

LaboMax는 서드파티 플러그인을 지원해야 합니다. 플러그인은 잠재적으로 악의적이거나 버그가 있을 수 있으므로, 핵심 시스템을 보호해야 합니다.

### 보안 요구사항

1. **프로세스 격리**: 플러그인 크래시가 Core를 영향하지 않음
2. **파일 시스템 제한**: 허용된 경로만 접근
3. **네트워크 제한**: 허용된 호스트만 접근
4. **리소스 제한**: CPU, 메모리, 실행 시간 제한
5. **권한 제어**: 최소 권한 원칙

## Decision

별도 프로세스에서 플러그인을 실행하는 샌드박스 아키텍처를 채택합니다.

### Architecture

```
LaboMax.Core Process
│
│  Named Pipes / gRPC
│
▼
LaboMax.Plugins.Host Process (Sandboxed)
│
├── SecuritySandbox
│   ├── FileSystem Restrictions
│   ├── Network Restrictions
│   └── Resource Limits
│
├── PluginLoader
│   └── AssemblyLoadContext (isolated)
│
└── Plugin Instances
    ├── Plugin A
    ├── Plugin B
    └── Plugin C
```

### 프로세스 격리

```csharp
// Core에서 Plugin Host 시작
var startInfo = new ProcessStartInfo
{
    FileName = "LaboMax.Plugins.Host.exe",
    Arguments = $"--parent-pid {Process.GetCurrentProcess().Id}",
    UseShellExecute = false,
    CreateNoWindow = true
};

// Parent 프로세스 감시 (Host에서)
public class ParentWatchdog : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            if (!IsParentAlive())
            {
                Environment.Exit(0); // Parent 종료 시 자동 종료
            }
            await Task.Delay(1000, ct);
        }
    }
}
```

### 파일 시스템 제한

```csharp
public class FileSystemSandbox
{
    private readonly HashSet<string> _allowedPaths;

    public bool IsPathAllowed(string path)
    {
        var normalized = Path.GetFullPath(path);
        return _allowedPaths.Any(allowed =>
            normalized.StartsWith(allowed, StringComparison.OrdinalIgnoreCase));
    }
}

// 기본 허용 경로
- %USERPROFILE%\Documents\LaboMax\
- %TEMP%\LaboMax\
- 플러그인별 데이터 폴더
```

### 리소스 제한

```csharp
public class ResourceLimits
{
    public int MaxMemoryMb { get; set; } = 512;
    public int MaxCpuPercent { get; set; } = 50;
    public int MaxExecutionTimeSeconds { get; set; } = 300;
    public int MaxConcurrentTasks { get; set; } = 5;
}

// Windows Job Object 사용
[DllImport("kernel32.dll")]
static extern IntPtr CreateJobObject(IntPtr lpJobAttributes, string lpName);
```

### 통신 프로토콜

```protobuf
// Named Pipes를 통한 통신
service PluginHostService {
    rpc LoadPlugin(LoadPluginRequest) returns (LoadPluginResponse);
    rpc ExecuteAction(ExecuteActionRequest) returns (ExecuteActionResponse);
    rpc UnloadPlugin(UnloadPluginRequest) returns (UnloadPluginResponse);
    rpc Ping(PingRequest) returns (PingResponse);
}
```

## Consequences

### Positive

- **강력한 격리**: 프로세스 레벨 보안 경계
- **안정성**: 플러그인 크래시가 시스템에 영향 없음
- **유연성**: 플러그인 핫 로드/언로드 가능
- **디버깅 용이**: 별도 프로세스로 독립 디버깅

### Negative

- **성능 오버헤드**: IPC 통신 비용
- **복잡성**: 다중 프로세스 관리
- **메모리 사용량**: 프로세스별 기본 메모리 소비

## Security Controls

| Control | Implementation |
|---------|----------------|
| Process Isolation | Separate executable |
| File System | Allowlist paths |
| Network | Allowlist hosts |
| Memory | Job Object limits |
| CPU | Job Object limits |
| Time | CancellationToken timeout |
| Permissions | Restricted token |

## References

- [Windows Job Objects](https://docs.microsoft.com/en-us/windows/win32/procthread/job-objects)
- [AssemblyLoadContext](https://docs.microsoft.com/en-us/dotnet/core/dependency-loading/understanding-assemblyloadcontext)
