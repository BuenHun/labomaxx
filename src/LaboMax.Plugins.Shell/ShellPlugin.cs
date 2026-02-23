using LaboMax.SDK;
using LaboMax.Shared;
using LaboMax.Shared.Models;
using Microsoft.Extensions.Logging;
using System.Diagnostics;
using System.Runtime.Versioning;
using System.Text;
using System.Text.RegularExpressions;

namespace LaboMax.Plugins.Shell;

/// <summary>
/// Shell/PowerShell/Cmd 실행 플러그인.
/// OpenClaw 스타일의 완전한 쉘 접근을 제공합니다.
/// </summary>
[SupportedOSPlatform("windows")]
[Plugin(
    Id = "labomax.shell",
    Name = "Shell Executor",
    Description = "PowerShell, Cmd, Bash 명령 실행 - 완전한 시스템 제어",
    Version = "1.0.0",
    Author = "LaboMax Team")]
public sealed class ShellPlugin : PluginBase
{
    private readonly ILogger<ShellPlugin> _logger;
    private readonly HashSet<string> _blockedCommands;
    private readonly HashSet<string> _blockedPatterns;

    public ShellPlugin(ILogger<ShellPlugin> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        // 위험한 명령 차단 목록
        _blockedCommands = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "format", "diskpart", "bcdedit", "reg delete",
            "shutdown /s", "shutdown /r", "del /s /q c:\\",
            "rd /s /q c:\\", "rmdir /s /q c:\\"
        };

        _blockedPatterns = new HashSet<string>
        {
            @"rm\s+-rf\s+/",  // Linux style dangerous
            @"del\s+/[sf]\s+.*\\windows",
            @"remove-item\s+-recurse.*\\windows",
        };
    }

    public override Task<Result<Unit>> InitializeAsync(IPluginContext context, CancellationToken ct)
    {
        _logger.LogInformation("Shell plugin initialized - Full system access enabled");
        return Task.FromResult(Result<Unit>.Success(Unit.Value));
    }

    #region PowerShell Actions

    /// <summary>
    /// PowerShell 명령을 실행합니다.
    /// </summary>
    [Action(
        Name = "ExecutePowerShell",
        Description = "PowerShell 명령 또는 스크립트를 실행합니다",
        Risk = RiskLevel.High)]
    public async Task<Result<ShellResult>> ExecutePowerShellAsync(
        [ActionParam(Description = "실행할 PowerShell 명령", Required = true)] string command,
        [ActionParam(Description = "작업 디렉토리")] string? workingDirectory = null,
        [ActionParam(Description = "타임아웃 (초)")] int timeoutSeconds = 300,
        [ActionParam(Description = "관리자 권한으로 실행")] bool elevated = false,
        CancellationToken ct = default)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(command))
                return Error.Validation("Command is required");

            var safetyCheck = ValidateCommand(command);
            if (safetyCheck.IsFailure)
                return Result<ShellResult>.Failure(safetyCheck.Error);

            _logger.LogInformation("Executing PowerShell: {Command}", TruncateForLog(command));

            var startInfo = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -Command \"{EscapePowerShellCommand(command)}\"",
                WorkingDirectory = workingDirectory ?? Environment.CurrentDirectory,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            if (elevated)
            {
                startInfo.Verb = "runas";
                startInfo.UseShellExecute = true;
                startInfo.RedirectStandardOutput = false;
                startInfo.RedirectStandardError = false;
            }

            return await ExecuteProcessAsync(startInfo, timeoutSeconds, ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "PowerShell execution failed");
            return Error.External($"PowerShell execution failed: {ex.Message}");
        }
    }

    /// <summary>
    /// PowerShell 스크립트 파일을 실행합니다.
    /// </summary>
    [Action(
        Name = "ExecutePowerShellScript",
        Description = "PowerShell 스크립트 파일(.ps1)을 실행합니다",
        Risk = RiskLevel.High)]
    public async Task<Result<ShellResult>> ExecutePowerShellScriptAsync(
        [ActionParam(Description = "스크립트 파일 경로", Required = true)] string scriptPath,
        [ActionParam(Description = "스크립트 인수")] string? arguments = null,
        [ActionParam(Description = "작업 디렉토리")] string? workingDirectory = null,
        [ActionParam(Description = "타임아웃 (초)")] int timeoutSeconds = 300,
        CancellationToken ct = default)
    {
        try
        {
            if (!File.Exists(scriptPath))
                return Error.NotFound($"Script file not found: {scriptPath}");

            var scriptContent = await File.ReadAllTextAsync(scriptPath, ct);
            var safetyCheck = ValidateCommand(scriptContent);
            if (safetyCheck.IsFailure)
                return Result<ShellResult>.Failure(safetyCheck.Error);

            _logger.LogInformation("Executing PowerShell script: {Path}", scriptPath);

            var args = $"-NoProfile -ExecutionPolicy Bypass -File \"{scriptPath}\"";
            if (!string.IsNullOrEmpty(arguments))
                args += $" {arguments}";

            var startInfo = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = args,
                WorkingDirectory = workingDirectory ?? Path.GetDirectoryName(scriptPath) ?? Environment.CurrentDirectory,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            return await ExecuteProcessAsync(startInfo, timeoutSeconds, ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "PowerShell script execution failed");
            return Error.External($"Script execution failed: {ex.Message}");
        }
    }

    #endregion

    #region Cmd Actions

    /// <summary>
    /// Windows 명령 프롬프트 명령을 실행합니다.
    /// </summary>
    [Action(
        Name = "ExecuteCmd",
        Description = "Windows CMD 명령을 실행합니다",
        Risk = RiskLevel.High)]
    public async Task<Result<ShellResult>> ExecuteCmdAsync(
        [ActionParam(Description = "실행할 CMD 명령", Required = true)] string command,
        [ActionParam(Description = "작업 디렉토리")] string? workingDirectory = null,
        [ActionParam(Description = "타임아웃 (초)")] int timeoutSeconds = 300,
        CancellationToken ct = default)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(command))
                return Error.Validation("Command is required");

            var safetyCheck = ValidateCommand(command);
            if (safetyCheck.IsFailure)
                return Result<ShellResult>.Failure(safetyCheck.Error);

            _logger.LogInformation("Executing CMD: {Command}", TruncateForLog(command));

            var startInfo = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c {command}",
                WorkingDirectory = workingDirectory ?? Environment.CurrentDirectory,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.GetEncoding(949) // Korean code page
            };

            return await ExecuteProcessAsync(startInfo, timeoutSeconds, ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "CMD execution failed");
            return Error.External($"CMD execution failed: {ex.Message}");
        }
    }

    /// <summary>
    /// 배치 파일을 실행합니다.
    /// </summary>
    [Action(
        Name = "ExecuteBatchFile",
        Description = "배치 파일(.bat, .cmd)을 실행합니다",
        Risk = RiskLevel.High)]
    public async Task<Result<ShellResult>> ExecuteBatchFileAsync(
        [ActionParam(Description = "배치 파일 경로", Required = true)] string batchPath,
        [ActionParam(Description = "인수")] string? arguments = null,
        [ActionParam(Description = "작업 디렉토리")] string? workingDirectory = null,
        [ActionParam(Description = "타임아웃 (초)")] int timeoutSeconds = 300,
        CancellationToken ct = default)
    {
        try
        {
            if (!File.Exists(batchPath))
                return Error.NotFound($"Batch file not found: {batchPath}");

            _logger.LogInformation("Executing batch file: {Path}", batchPath);

            var args = $"/c \"{batchPath}\"";
            if (!string.IsNullOrEmpty(arguments))
                args += $" {arguments}";

            var startInfo = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = args,
                WorkingDirectory = workingDirectory ?? Path.GetDirectoryName(batchPath) ?? Environment.CurrentDirectory,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            return await ExecuteProcessAsync(startInfo, timeoutSeconds, ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Batch execution failed");
            return Error.External($"Batch execution failed: {ex.Message}");
        }
    }

    #endregion

    #region Bash Actions (WSL)

    /// <summary>
    /// WSL(Windows Subsystem for Linux)에서 Bash 명령을 실행합니다.
    /// </summary>
    [Action(
        Name = "ExecuteBash",
        Description = "WSL을 통해 Linux Bash 명령을 실행합니다",
        Risk = RiskLevel.High)]
    public async Task<Result<ShellResult>> ExecuteBashAsync(
        [ActionParam(Description = "실행할 Bash 명령", Required = true)] string command,
        [ActionParam(Description = "WSL 배포판")] string? distribution = null,
        [ActionParam(Description = "타임아웃 (초)")] int timeoutSeconds = 300,
        CancellationToken ct = default)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(command))
                return Error.Validation("Command is required");

            _logger.LogInformation("Executing Bash via WSL: {Command}", TruncateForLog(command));

            var wslArgs = string.IsNullOrEmpty(distribution)
                ? $"-e bash -c \"{command.Replace("\"", "\\\"")}\""
                : $"-d {distribution} -e bash -c \"{command.Replace("\"", "\\\"")}\"";

            var startInfo = new ProcessStartInfo
            {
                FileName = "wsl.exe",
                Arguments = wslArgs,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            return await ExecuteProcessAsync(startInfo, timeoutSeconds, ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Bash execution failed");
            return Error.External($"Bash execution failed: {ex.Message}");
        }
    }

    #endregion

    #region Utility Actions

    /// <summary>
    /// 환경 변수를 가져옵니다.
    /// </summary>
    [Action(
        Name = "GetEnvironmentVariable",
        Description = "환경 변수 값을 가져옵니다",
        Risk = RiskLevel.Low)]
    public Task<Result<string?>> GetEnvironmentVariableAsync(
        [ActionParam(Description = "환경 변수 이름", Required = true)] string name,
        CancellationToken ct = default)
    {
        try
        {
            var value = Environment.GetEnvironmentVariable(name);
            return Task.FromResult(Result<string?>.Success(value));
        }
        catch (Exception ex)
        {
            return Task.FromResult<Result<string?>>(Error.External($"Failed: {ex.Message}"));
        }
    }

    /// <summary>
    /// 환경 변수를 설정합니다.
    /// </summary>
    [Action(
        Name = "SetEnvironmentVariable",
        Description = "환경 변수를 설정합니다 (현재 프로세스 범위)",
        Risk = RiskLevel.Medium)]
    public Task<Result<Unit>> SetEnvironmentVariableAsync(
        [ActionParam(Description = "환경 변수 이름", Required = true)] string name,
        [ActionParam(Description = "값", Required = true)] string value,
        CancellationToken ct = default)
    {
        try
        {
            Environment.SetEnvironmentVariable(name, value);
            _logger.LogInformation("Set environment variable: {Name}", name);
            return Task.FromResult(Result<Unit>.Success(Unit.Value));
        }
        catch (Exception ex)
        {
            return Task.FromResult<Result<Unit>>(Error.External($"Failed: {ex.Message}"));
        }
    }

    /// <summary>
    /// 모든 환경 변수를 가져옵니다.
    /// </summary>
    [Action(
        Name = "GetAllEnvironmentVariables",
        Description = "모든 환경 변수를 가져옵니다",
        Risk = RiskLevel.Low)]
    public Task<Result<Dictionary<string, string>>> GetAllEnvironmentVariablesAsync(
        CancellationToken ct = default)
    {
        try
        {
            var vars = Environment.GetEnvironmentVariables();
            var result = new Dictionary<string, string>();
            foreach (System.Collections.DictionaryEntry entry in vars)
            {
                result[entry.Key?.ToString() ?? ""] = entry.Value?.ToString() ?? "";
            }
            return Task.FromResult(Result<Dictionary<string, string>>.Success(result));
        }
        catch (Exception ex)
        {
            return Task.FromResult<Result<Dictionary<string, string>>>(Error.External($"Failed: {ex.Message}"));
        }
    }

    /// <summary>
    /// 현재 작업 디렉토리를 가져옵니다.
    /// </summary>
    [Action(
        Name = "GetCurrentDirectory",
        Description = "현재 작업 디렉토리를 가져옵니다",
        Risk = RiskLevel.Low)]
    public Task<Result<string>> GetCurrentDirectoryAsync(CancellationToken ct = default)
    {
        return Task.FromResult(Result<string>.Success(Environment.CurrentDirectory));
    }

    /// <summary>
    /// WSL 배포판 목록을 가져옵니다.
    /// </summary>
    [Action(
        Name = "GetWslDistributions",
        Description = "설치된 WSL 배포판 목록을 가져옵니다",
        Risk = RiskLevel.Low)]
    public async Task<Result<string[]>> GetWslDistributionsAsync(CancellationToken ct = default)
    {
        try
        {
            var result = await ExecuteProcessAsync(new ProcessStartInfo
            {
                FileName = "wsl.exe",
                Arguments = "-l -q",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.Unicode
            }, 30, ct);

            if (result.IsFailure)
                return Result<string[]>.Failure(result.Error);

            var distributions = result.Value.Output
                .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim().Replace("\0", ""))
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .ToArray();

            return Result<string[]>.Success(distributions);
        }
        catch (Exception ex)
        {
            return Error.External($"Failed to get WSL distributions: {ex.Message}");
        }
    }

    #endregion

    #region Helper Methods

    private Result<Unit> ValidateCommand(string command)
    {
        var lowerCommand = command.ToLowerInvariant();

        foreach (var blocked in _blockedCommands)
        {
            if (lowerCommand.Contains(blocked, StringComparison.OrdinalIgnoreCase))
            {
                _logger.LogWarning("Blocked dangerous command: {Command}", TruncateForLog(command));
                return Error.Validation($"Command contains blocked pattern: {blocked}");
            }
        }

        foreach (var pattern in _blockedPatterns)
        {
            if (Regex.IsMatch(command, pattern, RegexOptions.IgnoreCase))
            {
                _logger.LogWarning("Blocked dangerous command pattern: {Command}", TruncateForLog(command));
                return Error.Validation("Command matches dangerous pattern");
            }
        }

        return Result.Success();
    }

    private async Task<Result<ShellResult>> ExecuteProcessAsync(
        ProcessStartInfo startInfo,
        int timeoutSeconds,
        CancellationToken ct)
    {
        using var process = new Process { StartInfo = startInfo };
        var outputBuilder = new StringBuilder();
        var errorBuilder = new StringBuilder();

        if (startInfo.RedirectStandardOutput)
        {
            process.OutputDataReceived += (_, e) =>
            {
                if (e.Data != null) outputBuilder.AppendLine(e.Data);
            };
        }

        if (startInfo.RedirectStandardError)
        {
            process.ErrorDataReceived += (_, e) =>
            {
                if (e.Data != null) errorBuilder.AppendLine(e.Data);
            };
        }

        var stopwatch = Stopwatch.StartNew();
        process.Start();

        if (startInfo.RedirectStandardOutput)
            process.BeginOutputReadLine();
        if (startInfo.RedirectStandardError)
            process.BeginErrorReadLine();

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));

        try
        {
            await process.WaitForExitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            return Error.Timeout($"Command timed out after {timeoutSeconds} seconds");
        }

        stopwatch.Stop();

        var result = new ShellResult(
            ExitCode: process.ExitCode,
            Output: outputBuilder.ToString().Trim(),
            Error: errorBuilder.ToString().Trim(),
            ExecutionTimeMs: stopwatch.ElapsedMilliseconds
        );

        _logger.LogDebug("Command completed with exit code {ExitCode} in {Ms}ms",
            result.ExitCode, result.ExecutionTimeMs);

        return Result<ShellResult>.Success(result);
    }

    private static string EscapePowerShellCommand(string command)
    {
        return command.Replace("\"", "`\"").Replace("$", "`$");
    }

    private static string TruncateForLog(string text, int maxLength = 100)
    {
        return text.Length <= maxLength ? text : text[..maxLength] + "...";
    }

    #endregion

    public override Task<Result<Unit>> ShutdownAsync(CancellationToken ct = default)
    {
        _logger.LogInformation("Shell plugin shutting down");
        return Task.FromResult(Result.Success());
    }
}

/// <summary>
/// Shell 실행 결과
/// </summary>
public record ShellResult(
    int ExitCode,
    string Output,
    string Error,
    long ExecutionTimeMs
);
