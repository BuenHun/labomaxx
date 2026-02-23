using LaboMax.SDK;
using LaboMax.Shared;
using LaboMax.Shared.Models;
using Microsoft.Extensions.Logging;
using System.Diagnostics;
using System.Runtime.Versioning;
using System.Text;
using System.Text.RegularExpressions;

namespace LaboMax.Plugins.Git;

/// <summary>
/// Git 플러그인 - 버전 관리 자동화.
/// OpenClaw 스타일의 Git 작업 지원.
/// </summary>
[SupportedOSPlatform("windows")]
[Plugin(
    Id = "labomax.git",
    Name = "Git Plugin",
    Description = "Git 버전 관리 - clone, commit, push, branch, merge 등",
    Version = "1.0.0",
    Author = "LaboMax Team")]
public sealed class GitPlugin : PluginBase
{
    private readonly ILogger<GitPlugin> _logger;
    private string _workingDirectory;

    public GitPlugin(ILogger<GitPlugin> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _workingDirectory = Environment.CurrentDirectory;
    }

    public override Task<Result<Unit>> InitializeAsync(IPluginContext context, CancellationToken ct)
    {
        _logger.LogInformation("Git plugin initialized");
        return Task.FromResult(Result<Unit>.Success(Unit.Value));
    }

    #region Repository Actions

    /// <summary>
    /// Git 저장소를 클론합니다.
    /// </summary>
    [Action(
        Name = "Clone",
        Description = "원격 저장소를 로컬에 클론합니다",
        Risk = RiskLevel.Low)]
    public async Task<Result<GitResult>> CloneAsync(
        [ActionParam(Description = "저장소 URL", Required = true)] string url,
        [ActionParam(Description = "로컬 경로", Required = true)] string path,
        [ActionParam(Description = "브랜치")] string? branch = null,
        [ActionParam(Description = "얕은 클론 (depth=1)")] bool shallow = false,
        CancellationToken ct = default)
    {
        var args = new StringBuilder("clone");

        if (!string.IsNullOrEmpty(branch))
            args.Append($" -b {branch}");

        if (shallow)
            args.Append(" --depth 1");

        args.Append($" \"{url}\" \"{path}\"");

        return await ExecuteGitCommandAsync(args.ToString(), null, ct);
    }

    /// <summary>
    /// Git 저장소를 초기화합니다.
    /// </summary>
    [Action(
        Name = "Init",
        Description = "새로운 Git 저장소를 초기화합니다",
        Risk = RiskLevel.Low)]
    public async Task<Result<GitResult>> InitAsync(
        [ActionParam(Description = "경로")] string? path = null,
        [ActionParam(Description = "기본 브랜치 이름")] string initialBranch = "main",
        CancellationToken ct = default)
    {
        var args = $"init -b {initialBranch}";
        return await ExecuteGitCommandAsync(args, path ?? _workingDirectory, ct);
    }

    /// <summary>
    /// 작업 디렉토리를 설정합니다.
    /// </summary>
    [Action(
        Name = "SetWorkingDirectory",
        Description = "Git 작업 디렉토리를 설정합니다",
        Risk = RiskLevel.Low)]
    public Task<Result<Unit>> SetWorkingDirectoryAsync(
        [ActionParam(Description = "작업 디렉토리", Required = true)] string path,
        CancellationToken ct = default)
    {
        if (!Directory.Exists(path))
            return Task.FromResult<Result<Unit>>(Error.NotFound($"Directory not found: {path}"));

        _workingDirectory = path;
        _logger.LogInformation("Working directory set to {Path}", path);

        return Task.FromResult(Result<Unit>.Success(Unit.Value));
    }

    #endregion

    #region Status & Log

    /// <summary>
    /// Git 상태를 확인합니다.
    /// </summary>
    [Action(
        Name = "Status",
        Description = "현재 저장소의 상태를 확인합니다",
        Risk = RiskLevel.Low)]
    public async Task<Result<GitStatusResult>> StatusAsync(
        [ActionParam(Description = "경로")] string? path = null,
        CancellationToken ct = default)
    {
        var result = await ExecuteGitCommandAsync("status --porcelain", path, ct);
        if (result.IsFailure)
            return Result<GitStatusResult>.Failure(result.Error);

        var lines = result.Value.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var staged = new List<string>();
        var unstaged = new List<string>();
        var untracked = new List<string>();

        foreach (var line in lines)
        {
            if (line.Length < 3) continue;

            var status = line[..2];
            var file = line[3..].Trim();

            if (status[0] != ' ' && status[0] != '?')
                staged.Add(file);

            if (status[1] != ' ')
                unstaged.Add(file);

            if (status == "??")
                untracked.Add(file);
        }

        // 브랜치 정보
        var branchResult = await ExecuteGitCommandAsync("branch --show-current", path, ct);
        var currentBranch = branchResult.IsSuccess ? branchResult.Value.Output.Trim() : "unknown";

        return Result<GitStatusResult>.Success(new GitStatusResult(
            Branch: currentBranch,
            Staged: staged,
            Unstaged: unstaged,
            Untracked: untracked,
            IsClean: staged.Count == 0 && unstaged.Count == 0 && untracked.Count == 0
        ));
    }

    /// <summary>
    /// Git 로그를 조회합니다.
    /// </summary>
    [Action(
        Name = "Log",
        Description = "커밋 로그를 조회합니다",
        Risk = RiskLevel.Low)]
    public async Task<Result<List<GitCommit>>> LogAsync(
        [ActionParam(Description = "최대 개수")] int maxCount = 10,
        [ActionParam(Description = "포맷 (oneline, short, full)")] string format = "oneline",
        [ActionParam(Description = "경로")] string? path = null,
        CancellationToken ct = default)
    {
        var formatStr = format switch
        {
            "oneline" => "%H|%an|%ae|%s|%ci",
            "short" => "%H|%an|%ae|%s|%ci|%b",
            _ => "%H|%an|%ae|%s|%ci|%b"
        };

        var result = await ExecuteGitCommandAsync($"log -n {maxCount} --format=\"{formatStr}\"", path, ct);
        if (result.IsFailure)
            return Result<List<GitCommit>>.Failure(result.Error);

        var commits = new List<GitCommit>();
        var lines = result.Value.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries);

        foreach (var line in lines)
        {
            var parts = line.Split('|');
            if (parts.Length >= 5)
            {
                commits.Add(new GitCommit(
                    Hash: parts[0],
                    Author: parts[1],
                    Email: parts[2],
                    Subject: parts[3],
                    Date: DateTime.TryParse(parts[4], out var date) ? date : DateTime.MinValue,
                    Body: parts.Length > 5 ? parts[5] : null
                ));
            }
        }

        return Result<List<GitCommit>>.Success(commits);
    }

    /// <summary>
    /// Git diff를 확인합니다.
    /// </summary>
    [Action(
        Name = "Diff",
        Description = "변경 사항 diff를 확인합니다",
        Risk = RiskLevel.Low)]
    public async Task<Result<string>> DiffAsync(
        [ActionParam(Description = "파일 경로")] string? file = null,
        [ActionParam(Description = "스테이지된 변경만")] bool staged = false,
        [ActionParam(Description = "경로")] string? path = null,
        CancellationToken ct = default)
    {
        var args = "diff";
        if (staged) args += " --cached";
        if (!string.IsNullOrEmpty(file)) args += $" -- \"{file}\"";

        var result = await ExecuteGitCommandAsync(args, path, ct);
        return result.IsSuccess
            ? Result<string>.Success(result.Value.Output)
            : Result<string>.Failure(result.Error);
    }

    #endregion

    #region Staging & Commit

    /// <summary>
    /// 파일을 스테이지에 추가합니다.
    /// </summary>
    [Action(
        Name = "Add",
        Description = "파일을 스테이지에 추가합니다",
        Risk = RiskLevel.Low)]
    public async Task<Result<GitResult>> AddAsync(
        [ActionParam(Description = "파일 경로 (. 은 전체)")] string files = ".",
        [ActionParam(Description = "경로")] string? path = null,
        CancellationToken ct = default)
    {
        return await ExecuteGitCommandAsync($"add {files}", path, ct);
    }

    /// <summary>
    /// 스테이지를 해제합니다.
    /// </summary>
    [Action(
        Name = "Unstage",
        Description = "파일의 스테이지를 해제합니다",
        Risk = RiskLevel.Low)]
    public async Task<Result<GitResult>> UnstageAsync(
        [ActionParam(Description = "파일 경로")] string files = ".",
        [ActionParam(Description = "경로")] string? path = null,
        CancellationToken ct = default)
    {
        return await ExecuteGitCommandAsync($"reset HEAD -- {files}", path, ct);
    }

    /// <summary>
    /// 커밋을 생성합니다.
    /// </summary>
    [Action(
        Name = "Commit",
        Description = "변경 사항을 커밋합니다",
        Risk = RiskLevel.Medium)]
    public async Task<Result<GitResult>> CommitAsync(
        [ActionParam(Description = "커밋 메시지", Required = true)] string message,
        [ActionParam(Description = "모든 변경 파일 자동 스테이지")] bool all = false,
        [ActionParam(Description = "빈 커밋 허용")] bool allowEmpty = false,
        [ActionParam(Description = "경로")] string? path = null,
        CancellationToken ct = default)
    {
        var args = new StringBuilder("commit");

        if (all) args.Append(" -a");
        if (allowEmpty) args.Append(" --allow-empty");

        // 메시지에서 특수문자 이스케이프
        var escapedMessage = message.Replace("\"", "\\\"");
        args.Append($" -m \"{escapedMessage}\"");

        return await ExecuteGitCommandAsync(args.ToString(), path, ct);
    }

    /// <summary>
    /// 마지막 커밋을 수정합니다.
    /// </summary>
    [Action(
        Name = "Amend",
        Description = "마지막 커밋을 수정합니다",
        Risk = RiskLevel.Medium)]
    public async Task<Result<GitResult>> AmendAsync(
        [ActionParam(Description = "새 커밋 메시지")] string? message = null,
        [ActionParam(Description = "경로")] string? path = null,
        CancellationToken ct = default)
    {
        var args = "commit --amend --no-edit";
        if (!string.IsNullOrEmpty(message))
        {
            var escapedMessage = message.Replace("\"", "\\\"");
            args = $"commit --amend -m \"{escapedMessage}\"";
        }

        return await ExecuteGitCommandAsync(args, path, ct);
    }

    #endregion

    #region Branch Operations

    /// <summary>
    /// 브랜치 목록을 조회합니다.
    /// </summary>
    [Action(
        Name = "ListBranches",
        Description = "브랜치 목록을 조회합니다",
        Risk = RiskLevel.Low)]
    public async Task<Result<GitBranchList>> ListBranchesAsync(
        [ActionParam(Description = "원격 브랜치 포함")] bool remote = false,
        [ActionParam(Description = "경로")] string? path = null,
        CancellationToken ct = default)
    {
        var args = remote ? "branch -a" : "branch";
        var result = await ExecuteGitCommandAsync(args, path, ct);

        if (result.IsFailure)
            return Result<GitBranchList>.Failure(result.Error);

        var branches = new List<string>();
        string? current = null;

        foreach (var line in result.Value.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var branch = line.Trim();
            if (branch.StartsWith("* "))
            {
                current = branch[2..];
                branches.Add(current);
            }
            else
            {
                branches.Add(branch);
            }
        }

        return Result<GitBranchList>.Success(new GitBranchList(
            Branches: branches,
            Current: current
        ));
    }

    /// <summary>
    /// 새 브랜치를 생성합니다.
    /// </summary>
    [Action(
        Name = "CreateBranch",
        Description = "새 브랜치를 생성합니다",
        Risk = RiskLevel.Low)]
    public async Task<Result<GitResult>> CreateBranchAsync(
        [ActionParam(Description = "브랜치 이름", Required = true)] string name,
        [ActionParam(Description = "시작 지점")] string? startPoint = null,
        [ActionParam(Description = "생성 후 체크아웃")] bool checkout = true,
        [ActionParam(Description = "경로")] string? path = null,
        CancellationToken ct = default)
    {
        var args = checkout ? "checkout -b" : "branch";
        args += $" {name}";

        if (!string.IsNullOrEmpty(startPoint))
            args += $" {startPoint}";

        return await ExecuteGitCommandAsync(args, path, ct);
    }

    /// <summary>
    /// 브랜치를 체크아웃합니다.
    /// </summary>
    [Action(
        Name = "Checkout",
        Description = "브랜치를 체크아웃합니다",
        Risk = RiskLevel.Low)]
    public async Task<Result<GitResult>> CheckoutAsync(
        [ActionParam(Description = "브랜치 또는 커밋", Required = true)] string target,
        [ActionParam(Description = "경로")] string? path = null,
        CancellationToken ct = default)
    {
        return await ExecuteGitCommandAsync($"checkout {target}", path, ct);
    }

    /// <summary>
    /// 브랜치를 삭제합니다.
    /// </summary>
    [Action(
        Name = "DeleteBranch",
        Description = "브랜치를 삭제합니다",
        Risk = RiskLevel.High)]
    public async Task<Result<GitResult>> DeleteBranchAsync(
        [ActionParam(Description = "브랜치 이름", Required = true)] string name,
        [ActionParam(Description = "강제 삭제")] bool force = false,
        [ActionParam(Description = "경로")] string? path = null,
        CancellationToken ct = default)
    {
        var flag = force ? "-D" : "-d";
        return await ExecuteGitCommandAsync($"branch {flag} {name}", path, ct);
    }

    /// <summary>
    /// 브랜치를 병합합니다.
    /// </summary>
    [Action(
        Name = "Merge",
        Description = "브랜치를 현재 브랜치에 병합합니다",
        Risk = RiskLevel.Medium)]
    public async Task<Result<GitResult>> MergeAsync(
        [ActionParam(Description = "병합할 브랜치", Required = true)] string branch,
        [ActionParam(Description = "Fast-forward만")] bool ffOnly = false,
        [ActionParam(Description = "No fast-forward")] bool noFf = false,
        [ActionParam(Description = "커밋 메시지")] string? message = null,
        [ActionParam(Description = "경로")] string? path = null,
        CancellationToken ct = default)
    {
        var args = new StringBuilder($"merge {branch}");

        if (ffOnly) args.Append(" --ff-only");
        else if (noFf) args.Append(" --no-ff");

        if (!string.IsNullOrEmpty(message))
            args.Append($" -m \"{message.Replace("\"", "\\\"")}\"");

        return await ExecuteGitCommandAsync(args.ToString(), path, ct);
    }

    /// <summary>
    /// Rebase를 수행합니다.
    /// </summary>
    [Action(
        Name = "Rebase",
        Description = "현재 브랜치를 리베이스합니다",
        Risk = RiskLevel.High)]
    public async Task<Result<GitResult>> RebaseAsync(
        [ActionParam(Description = "대상 브랜치", Required = true)] string onto,
        [ActionParam(Description = "경로")] string? path = null,
        CancellationToken ct = default)
    {
        return await ExecuteGitCommandAsync($"rebase {onto}", path, ct);
    }

    #endregion

    #region Remote Operations

    /// <summary>
    /// 원격 저장소에서 fetch합니다.
    /// </summary>
    [Action(
        Name = "Fetch",
        Description = "원격 저장소에서 변경 사항을 가져옵니다",
        Risk = RiskLevel.Low)]
    public async Task<Result<GitResult>> FetchAsync(
        [ActionParam(Description = "원격 이름")] string remote = "origin",
        [ActionParam(Description = "모든 원격")] bool all = false,
        [ActionParam(Description = "프룬 (삭제된 원격 브랜치 정리)")] bool prune = false,
        [ActionParam(Description = "경로")] string? path = null,
        CancellationToken ct = default)
    {
        var args = "fetch";
        if (all) args += " --all";
        else args += $" {remote}";
        if (prune) args += " --prune";

        return await ExecuteGitCommandAsync(args, path, ct);
    }

    /// <summary>
    /// 원격 저장소에서 pull합니다.
    /// </summary>
    [Action(
        Name = "Pull",
        Description = "원격 저장소에서 변경 사항을 가져와 병합합니다",
        Risk = RiskLevel.Medium)]
    public async Task<Result<GitResult>> PullAsync(
        [ActionParam(Description = "원격 이름")] string remote = "origin",
        [ActionParam(Description = "브랜치")] string? branch = null,
        [ActionParam(Description = "Rebase 모드")] bool rebase = false,
        [ActionParam(Description = "경로")] string? path = null,
        CancellationToken ct = default)
    {
        var args = new StringBuilder("pull");
        if (rebase) args.Append(" --rebase");
        args.Append($" {remote}");
        if (!string.IsNullOrEmpty(branch)) args.Append($" {branch}");

        return await ExecuteGitCommandAsync(args.ToString(), path, ct);
    }

    /// <summary>
    /// 원격 저장소로 push합니다.
    /// </summary>
    [Action(
        Name = "Push",
        Description = "변경 사항을 원격 저장소에 푸시합니다",
        Risk = RiskLevel.Medium)]
    public async Task<Result<GitResult>> PushAsync(
        [ActionParam(Description = "원격 이름")] string remote = "origin",
        [ActionParam(Description = "브랜치")] string? branch = null,
        [ActionParam(Description = "업스트림 설정")] bool setUpstream = false,
        [ActionParam(Description = "강제 푸시")] bool force = false,
        [ActionParam(Description = "태그 포함")] bool tags = false,
        [ActionParam(Description = "경로")] string? path = null,
        CancellationToken ct = default)
    {
        var args = new StringBuilder("push");

        if (setUpstream) args.Append(" -u");
        if (force) args.Append(" --force-with-lease");
        if (tags) args.Append(" --tags");

        args.Append($" {remote}");
        if (!string.IsNullOrEmpty(branch)) args.Append($" {branch}");

        return await ExecuteGitCommandAsync(args.ToString(), path, ct);
    }

    /// <summary>
    /// 원격 저장소 목록을 조회합니다.
    /// </summary>
    [Action(
        Name = "ListRemotes",
        Description = "원격 저장소 목록을 조회합니다",
        Risk = RiskLevel.Low)]
    public async Task<Result<List<GitRemote>>> ListRemotesAsync(
        [ActionParam(Description = "경로")] string? path = null,
        CancellationToken ct = default)
    {
        var result = await ExecuteGitCommandAsync("remote -v", path, ct);
        if (result.IsFailure)
            return Result<List<GitRemote>>.Failure(result.Error);

        var remotes = new Dictionary<string, GitRemote>();

        foreach (var line in result.Value.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var match = Regex.Match(line, @"^(\S+)\s+(\S+)\s+\((fetch|push)\)");
            if (match.Success)
            {
                var name = match.Groups[1].Value;
                var url = match.Groups[2].Value;
                var type = match.Groups[3].Value;

                if (!remotes.TryGetValue(name, out var remote))
                {
                    remote = new GitRemote(name, "", "");
                    remotes[name] = remote;
                }

                remotes[name] = type == "fetch"
                    ? remote with { FetchUrl = url }
                    : remote with { PushUrl = url };
            }
        }

        return Result<List<GitRemote>>.Success(remotes.Values.ToList());
    }

    #endregion

    #region Stash Operations

    /// <summary>
    /// 변경 사항을 stash합니다.
    /// </summary>
    [Action(
        Name = "Stash",
        Description = "현재 변경 사항을 임시 저장합니다",
        Risk = RiskLevel.Low)]
    public async Task<Result<GitResult>> StashAsync(
        [ActionParam(Description = "메시지")] string? message = null,
        [ActionParam(Description = "untracked 파일 포함")] bool includeUntracked = false,
        [ActionParam(Description = "경로")] string? path = null,
        CancellationToken ct = default)
    {
        var args = new StringBuilder("stash push");
        if (includeUntracked) args.Append(" -u");
        if (!string.IsNullOrEmpty(message)) args.Append($" -m \"{message}\"");

        return await ExecuteGitCommandAsync(args.ToString(), path, ct);
    }

    /// <summary>
    /// Stash를 적용합니다.
    /// </summary>
    [Action(
        Name = "StashPop",
        Description = "최근 stash를 적용하고 삭제합니다",
        Risk = RiskLevel.Low)]
    public async Task<Result<GitResult>> StashPopAsync(
        [ActionParam(Description = "경로")] string? path = null,
        CancellationToken ct = default)
    {
        return await ExecuteGitCommandAsync("stash pop", path, ct);
    }

    /// <summary>
    /// Stash 목록을 조회합니다.
    /// </summary>
    [Action(
        Name = "StashList",
        Description = "저장된 stash 목록을 조회합니다",
        Risk = RiskLevel.Low)]
    public async Task<Result<List<string>>> StashListAsync(
        [ActionParam(Description = "경로")] string? path = null,
        CancellationToken ct = default)
    {
        var result = await ExecuteGitCommandAsync("stash list", path, ct);
        if (result.IsFailure)
            return Result<List<string>>.Failure(result.Error);

        var stashes = result.Value.Output
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .ToList();

        return Result<List<string>>.Success(stashes);
    }

    #endregion

    #region Tags

    /// <summary>
    /// 태그를 생성합니다.
    /// </summary>
    [Action(
        Name = "CreateTag",
        Description = "새 태그를 생성합니다",
        Risk = RiskLevel.Low)]
    public async Task<Result<GitResult>> CreateTagAsync(
        [ActionParam(Description = "태그 이름", Required = true)] string name,
        [ActionParam(Description = "메시지 (annotated tag)")] string? message = null,
        [ActionParam(Description = "커밋")] string? commit = null,
        [ActionParam(Description = "경로")] string? path = null,
        CancellationToken ct = default)
    {
        var args = new StringBuilder("tag");

        if (!string.IsNullOrEmpty(message))
            args.Append($" -a -m \"{message}\"");

        args.Append($" {name}");

        if (!string.IsNullOrEmpty(commit))
            args.Append($" {commit}");

        return await ExecuteGitCommandAsync(args.ToString(), path, ct);
    }

    /// <summary>
    /// 태그 목록을 조회합니다.
    /// </summary>
    [Action(
        Name = "ListTags",
        Description = "태그 목록을 조회합니다",
        Risk = RiskLevel.Low)]
    public async Task<Result<List<string>>> ListTagsAsync(
        [ActionParam(Description = "경로")] string? path = null,
        CancellationToken ct = default)
    {
        var result = await ExecuteGitCommandAsync("tag -l", path, ct);
        if (result.IsFailure)
            return Result<List<string>>.Failure(result.Error);

        var tags = result.Value.Output
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .ToList();

        return Result<List<string>>.Success(tags);
    }

    #endregion

    #region Helper Methods

    private async Task<Result<GitResult>> ExecuteGitCommandAsync(
        string arguments,
        string? workingDirectory,
        CancellationToken ct)
    {
        var dir = workingDirectory ?? _workingDirectory;

        _logger.LogDebug("Executing: git {Args} in {Dir}", arguments, dir);

        try
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "git",
                    Arguments = arguments,
                    WorkingDirectory = dir,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                }
            };

            process.Start();

            var outputTask = process.StandardOutput.ReadToEndAsync(ct);
            var errorTask = process.StandardError.ReadToEndAsync(ct);

            await process.WaitForExitAsync(ct);

            var output = await outputTask;
            var error = await errorTask;

            if (process.ExitCode != 0)
            {
                _logger.LogWarning("Git command failed: {Error}", error);
                return Error.External($"Git error: {error}");
            }

            return Result<GitResult>.Success(new GitResult(
                ExitCode: process.ExitCode,
                Output: output,
                Error: error
            ));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Git command execution failed");
            return Error.External($"Failed to execute git: {ex.Message}");
        }
    }

    #endregion

    public override Task<Result<Unit>> ShutdownAsync(CancellationToken ct = default)
    {
        _logger.LogInformation("Git plugin shutting down");
        return Task.FromResult(Result.Success());
    }
}

#region DTOs

public record GitResult(int ExitCode, string Output, string Error);

public record GitStatusResult(
    string Branch,
    List<string> Staged,
    List<string> Unstaged,
    List<string> Untracked,
    bool IsClean
);

public record GitCommit(
    string Hash,
    string Author,
    string Email,
    string Subject,
    DateTime Date,
    string? Body
);

public record GitBranchList(List<string> Branches, string? Current);

public record GitRemote(string Name, string FetchUrl, string PushUrl);

#endregion
