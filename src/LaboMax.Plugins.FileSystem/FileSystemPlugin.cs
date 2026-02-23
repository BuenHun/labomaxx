using LaboMax.SDK;
using LaboMax.Shared;
using LaboMax.Shared.Models;
using Microsoft.Extensions.Logging;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace LaboMax.Plugins.FileSystem;

/// <summary>
/// File system operations plugin.
/// Provides safe file and directory operations with sandboxing.
/// </summary>
[Plugin("filesystem", "File System Operations", "1.0.0")]
public sealed class FileSystemPlugin : PluginBase
{
    private readonly ILogger<FileSystemPlugin> _logger;
    private readonly HashSet<string> _allowedPaths = new();
    private readonly HashSet<string> _blockedExtensions = new()
    {
        ".exe", ".dll", ".sys", ".bat", ".cmd", ".ps1", ".vbs", ".js"
    };
    private long _maxFileSize = 100 * 1024 * 1024; // 100MB default

    public FileSystemPlugin(ILogger<FileSystemPlugin> logger)
    {
        _logger = logger;
    }

    public override Task<Result<Unit>> InitializeAsync(
        IReadOnlyDictionary<string, string> config,
        CancellationToken ct = default)
    {
        if (config.TryGetValue("allowed_paths", out var paths))
        {
            foreach (var path in paths.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var normalizedPath = Path.GetFullPath(path.Trim());
                _allowedPaths.Add(normalizedPath);
                _logger.LogInformation("Allowed path: {Path}", normalizedPath);
            }
        }

        if (config.TryGetValue("blocked_extensions", out var extensions))
        {
            foreach (var ext in extensions.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var normalizedExt = ext.Trim().ToLowerInvariant();
                if (!normalizedExt.StartsWith('.'))
                    normalizedExt = "." + normalizedExt;
                _blockedExtensions.Add(normalizedExt);
            }
        }

        if (config.TryGetValue("max_file_size", out var maxSize))
        {
            if (long.TryParse(maxSize, out var size))
                _maxFileSize = size;
        }

        _logger.LogInformation("FileSystem plugin initialized with {Count} allowed paths",
            _allowedPaths.Count);

        return Task.FromResult(Result.Success());
    }

    /// <summary>
    /// Read file contents.
    /// </summary>
    [PluginAction("read_file", "Read file contents", RiskLevel.Low)]
    public async Task<Result<ReadFileResult>> ReadFileAsync(
        ReadFileInput input,
        CancellationToken ct = default)
    {
        var pathValidation = ValidatePath(input.Path, requireExists: true);
        if (pathValidation.IsFailure)
            return pathValidation.Error;

        var fullPath = Path.GetFullPath(input.Path);

        try
        {
            var fileInfo = new FileInfo(fullPath);

            if (fileInfo.Length > _maxFileSize)
                return Error.Validation($"File exceeds maximum size of {_maxFileSize} bytes");

            string content;
            if (input.Binary)
            {
                var bytes = await File.ReadAllBytesAsync(fullPath, ct);
                content = Convert.ToBase64String(bytes);
            }
            else
            {
                var encoding = GetEncoding(input.Encoding);
                content = await File.ReadAllTextAsync(fullPath, encoding, ct);
            }

            _logger.LogDebug("Read file: {Path}, Size: {Size}", fullPath, fileInfo.Length);

            return new ReadFileResult
            {
                Path = fullPath,
                Content = content,
                Size = fileInfo.Length,
                LastModified = fileInfo.LastWriteTimeUtc,
                IsBinary = input.Binary
            };
        }
        catch (UnauthorizedAccessException)
        {
            return Error.Forbidden($"Access denied: {fullPath}");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to read file: {Path}", fullPath);
            return Error.Internal($"Failed to read file: {ex.Message}");
        }
    }

    /// <summary>
    /// Write content to a file.
    /// </summary>
    [PluginAction("write_file", "Write content to a file", RiskLevel.Medium)]
    public async Task<Result<WriteFileResult>> WriteFileAsync(
        WriteFileInput input,
        CancellationToken ct = default)
    {
        var pathValidation = ValidatePath(input.Path, requireExists: false);
        if (pathValidation.IsFailure)
            return pathValidation.Error;

        var fullPath = Path.GetFullPath(input.Path);
        var extension = Path.GetExtension(fullPath).ToLowerInvariant();

        if (_blockedExtensions.Contains(extension))
            return Error.Forbidden($"Writing to {extension} files is not allowed");

        try
        {
            var directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                if (input.CreateDirectory)
                    Directory.CreateDirectory(directory);
                else
                    return Error.NotFound($"Directory does not exist: {directory}");
            }

            if (input.Binary)
            {
                var bytes = Convert.FromBase64String(input.Content);
                await File.WriteAllBytesAsync(fullPath, bytes, ct);
            }
            else
            {
                var encoding = GetEncoding(input.Encoding);
                if (input.Append)
                    await File.AppendAllTextAsync(fullPath, input.Content, encoding, ct);
                else
                    await File.WriteAllTextAsync(fullPath, input.Content, encoding, ct);
            }

            var fileInfo = new FileInfo(fullPath);

            _logger.LogInformation("Wrote file: {Path}, Size: {Size}", fullPath, fileInfo.Length);

            return new WriteFileResult
            {
                Path = fullPath,
                Size = fileInfo.Length,
                Created = !input.Append || !File.Exists(fullPath)
            };
        }
        catch (UnauthorizedAccessException)
        {
            return Error.Forbidden($"Access denied: {fullPath}");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to write file: {Path}", fullPath);
            return Error.Internal($"Failed to write file: {ex.Message}");
        }
    }

    /// <summary>
    /// Delete a file.
    /// </summary>
    [PluginAction("delete_file", "Delete a file", RiskLevel.HighRisk)]
    public Task<Result<DeleteResult>> DeleteFileAsync(
        DeleteInput input,
        CancellationToken ct = default)
    {
        var pathValidation = ValidatePath(input.Path, requireExists: true);
        if (pathValidation.IsFailure)
            return Task.FromResult<Result<DeleteResult>>(pathValidation.Error);

        var fullPath = Path.GetFullPath(input.Path);

        try
        {
            if (!File.Exists(fullPath))
                return Task.FromResult<Result<DeleteResult>>(Error.NotFound($"File not found: {fullPath}"));

            File.Delete(fullPath);

            _logger.LogInformation("Deleted file: {Path}", fullPath);

            return Task.FromResult<Result<DeleteResult>>(new DeleteResult
            {
                Path = fullPath,
                Deleted = true
            });
        }
        catch (UnauthorizedAccessException)
        {
            return Task.FromResult<Result<DeleteResult>>(Error.Forbidden($"Access denied: {fullPath}"));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to delete file: {Path}", fullPath);
            return Task.FromResult<Result<DeleteResult>>(Error.Internal($"Failed to delete file: {ex.Message}"));
        }
    }

    /// <summary>
    /// Copy a file.
    /// </summary>
    [PluginAction("copy_file", "Copy a file", RiskLevel.Medium)]
    public Task<Result<CopyResult>> CopyFileAsync(
        CopyInput input,
        CancellationToken ct = default)
    {
        var sourceValidation = ValidatePath(input.Source, requireExists: true);
        if (sourceValidation.IsFailure)
            return Task.FromResult<Result<CopyResult>>(sourceValidation.Error);

        var destValidation = ValidatePath(input.Destination, requireExists: false);
        if (destValidation.IsFailure)
            return Task.FromResult<Result<CopyResult>>(destValidation.Error);

        var sourcePath = Path.GetFullPath(input.Source);
        var destPath = Path.GetFullPath(input.Destination);

        try
        {
            if (!File.Exists(sourcePath))
                return Task.FromResult<Result<CopyResult>>(Error.NotFound($"Source file not found: {sourcePath}"));

            var destDir = Path.GetDirectoryName(destPath);
            if (!string.IsNullOrEmpty(destDir) && !Directory.Exists(destDir))
                Directory.CreateDirectory(destDir);

            File.Copy(sourcePath, destPath, input.Overwrite);

            var fileInfo = new FileInfo(destPath);

            _logger.LogInformation("Copied file: {Source} -> {Dest}", sourcePath, destPath);

            return Task.FromResult<Result<CopyResult>>(new CopyResult
            {
                Source = sourcePath,
                Destination = destPath,
                Size = fileInfo.Length
            });
        }
        catch (IOException ex) when (ex.Message.Contains("already exists"))
        {
            return Task.FromResult<Result<CopyResult>>(
                Error.Conflict($"Destination file already exists: {destPath}"));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to copy file: {Source}", sourcePath);
            return Task.FromResult<Result<CopyResult>>(Error.Internal($"Failed to copy file: {ex.Message}"));
        }
    }

    /// <summary>
    /// Move a file.
    /// </summary>
    [PluginAction("move_file", "Move a file", RiskLevel.Medium)]
    public Task<Result<MoveResult>> MoveFileAsync(
        MoveInput input,
        CancellationToken ct = default)
    {
        var sourceValidation = ValidatePath(input.Source, requireExists: true);
        if (sourceValidation.IsFailure)
            return Task.FromResult<Result<MoveResult>>(sourceValidation.Error);

        var destValidation = ValidatePath(input.Destination, requireExists: false);
        if (destValidation.IsFailure)
            return Task.FromResult<Result<MoveResult>>(destValidation.Error);

        var sourcePath = Path.GetFullPath(input.Source);
        var destPath = Path.GetFullPath(input.Destination);

        try
        {
            if (!File.Exists(sourcePath))
                return Task.FromResult<Result<MoveResult>>(Error.NotFound($"Source file not found: {sourcePath}"));

            var destDir = Path.GetDirectoryName(destPath);
            if (!string.IsNullOrEmpty(destDir) && !Directory.Exists(destDir))
                Directory.CreateDirectory(destDir);

            File.Move(sourcePath, destPath, input.Overwrite);

            _logger.LogInformation("Moved file: {Source} -> {Dest}", sourcePath, destPath);

            return Task.FromResult<Result<MoveResult>>(new MoveResult
            {
                Source = sourcePath,
                Destination = destPath
            });
        }
        catch (IOException ex) when (ex.Message.Contains("already exists"))
        {
            return Task.FromResult<Result<MoveResult>>(
                Error.Conflict($"Destination file already exists: {destPath}"));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to move file: {Source}", sourcePath);
            return Task.FromResult<Result<MoveResult>>(Error.Internal($"Failed to move file: {ex.Message}"));
        }
    }

    /// <summary>
    /// List directory contents.
    /// </summary>
    [PluginAction("list_directory", "List directory contents", RiskLevel.Low)]
    public Task<Result<ListDirectoryResult>> ListDirectoryAsync(
        ListDirectoryInput input,
        CancellationToken ct = default)
    {
        var pathValidation = ValidatePath(input.Path, requireExists: true);
        if (pathValidation.IsFailure)
            return Task.FromResult<Result<ListDirectoryResult>>(pathValidation.Error);

        var fullPath = Path.GetFullPath(input.Path);

        try
        {
            if (!Directory.Exists(fullPath))
                return Task.FromResult<Result<ListDirectoryResult>>(Error.NotFound($"Directory not found: {fullPath}"));

            var searchOption = input.Recursive
                ? SearchOption.AllDirectories
                : SearchOption.TopDirectoryOnly;

            var pattern = string.IsNullOrWhiteSpace(input.Pattern) ? "*" : input.Pattern;

            var entries = new List<FileSystemEntry>();

            if (input.IncludeDirectories)
            {
                foreach (var dir in Directory.EnumerateDirectories(fullPath, pattern, searchOption))
                {
                    var dirInfo = new DirectoryInfo(dir);
                    entries.Add(new FileSystemEntry
                    {
                        Path = dir,
                        Name = dirInfo.Name,
                        IsDirectory = true,
                        Size = 0,
                        LastModified = dirInfo.LastWriteTimeUtc
                    });
                }
            }

            if (input.IncludeFiles)
            {
                foreach (var file in Directory.EnumerateFiles(fullPath, pattern, searchOption))
                {
                    var fileInfo = new FileInfo(file);
                    entries.Add(new FileSystemEntry
                    {
                        Path = file,
                        Name = fileInfo.Name,
                        IsDirectory = false,
                        Size = fileInfo.Length,
                        LastModified = fileInfo.LastWriteTimeUtc
                    });
                }
            }

            return Task.FromResult<Result<ListDirectoryResult>>(new ListDirectoryResult
            {
                Path = fullPath,
                Entries = entries.OrderBy(e => !e.IsDirectory).ThenBy(e => e.Name).ToArray(),
                TotalCount = entries.Count
            });
        }
        catch (UnauthorizedAccessException)
        {
            return Task.FromResult<Result<ListDirectoryResult>>(Error.Forbidden($"Access denied: {fullPath}"));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to list directory: {Path}", fullPath);
            return Task.FromResult<Result<ListDirectoryResult>>(Error.Internal($"Failed to list directory: {ex.Message}"));
        }
    }

    /// <summary>
    /// Create a directory.
    /// </summary>
    [PluginAction("create_directory", "Create a directory", RiskLevel.Low)]
    public Task<Result<CreateDirectoryResult>> CreateDirectoryAsync(
        CreateDirectoryInput input,
        CancellationToken ct = default)
    {
        var pathValidation = ValidatePath(input.Path, requireExists: false);
        if (pathValidation.IsFailure)
            return Task.FromResult<Result<CreateDirectoryResult>>(pathValidation.Error);

        var fullPath = Path.GetFullPath(input.Path);

        try
        {
            var dirInfo = Directory.CreateDirectory(fullPath);

            _logger.LogInformation("Created directory: {Path}", fullPath);

            return Task.FromResult<Result<CreateDirectoryResult>>(new CreateDirectoryResult
            {
                Path = fullPath,
                Created = dirInfo.Exists
            });
        }
        catch (UnauthorizedAccessException)
        {
            return Task.FromResult<Result<CreateDirectoryResult>>(Error.Forbidden($"Access denied: {fullPath}"));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to create directory: {Path}", fullPath);
            return Task.FromResult<Result<CreateDirectoryResult>>(Error.Internal($"Failed to create directory: {ex.Message}"));
        }
    }

    /// <summary>
    /// Delete a directory.
    /// </summary>
    [PluginAction("delete_directory", "Delete a directory", RiskLevel.Critical)]
    public Task<Result<DeleteResult>> DeleteDirectoryAsync(
        DeleteDirectoryInput input,
        CancellationToken ct = default)
    {
        var pathValidation = ValidatePath(input.Path, requireExists: true);
        if (pathValidation.IsFailure)
            return Task.FromResult<Result<DeleteResult>>(pathValidation.Error);

        var fullPath = Path.GetFullPath(input.Path);

        try
        {
            if (!Directory.Exists(fullPath))
                return Task.FromResult<Result<DeleteResult>>(Error.NotFound($"Directory not found: {fullPath}"));

            Directory.Delete(fullPath, input.Recursive);

            _logger.LogInformation("Deleted directory: {Path}, Recursive: {Recursive}",
                fullPath, input.Recursive);

            return Task.FromResult<Result<DeleteResult>>(new DeleteResult
            {
                Path = fullPath,
                Deleted = true
            });
        }
        catch (IOException) when (!input.Recursive)
        {
            return Task.FromResult<Result<DeleteResult>>(
                Error.Conflict($"Directory is not empty. Use recursive=true to delete: {fullPath}"));
        }
        catch (UnauthorizedAccessException)
        {
            return Task.FromResult<Result<DeleteResult>>(Error.Forbidden($"Access denied: {fullPath}"));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to delete directory: {Path}", fullPath);
            return Task.FromResult<Result<DeleteResult>>(Error.Internal($"Failed to delete directory: {ex.Message}"));
        }
    }

    /// <summary>
    /// Get file information.
    /// </summary>
    [PluginAction("get_info", "Get file or directory information", RiskLevel.Low)]
    public Task<Result<FileInfoResult>> GetInfoAsync(
        GetInfoInput input,
        CancellationToken ct = default)
    {
        var pathValidation = ValidatePath(input.Path, requireExists: true);
        if (pathValidation.IsFailure)
            return Task.FromResult<Result<FileInfoResult>>(pathValidation.Error);

        var fullPath = Path.GetFullPath(input.Path);

        try
        {
            if (File.Exists(fullPath))
            {
                var fileInfo = new FileInfo(fullPath);
                return Task.FromResult<Result<FileInfoResult>>(new FileInfoResult
                {
                    Path = fullPath,
                    Name = fileInfo.Name,
                    IsDirectory = false,
                    Size = fileInfo.Length,
                    CreatedAt = fileInfo.CreationTimeUtc,
                    LastModified = fileInfo.LastWriteTimeUtc,
                    LastAccessed = fileInfo.LastAccessTimeUtc,
                    Extension = fileInfo.Extension,
                    IsReadOnly = fileInfo.IsReadOnly
                });
            }
            else if (Directory.Exists(fullPath))
            {
                var dirInfo = new DirectoryInfo(fullPath);
                return Task.FromResult<Result<FileInfoResult>>(new FileInfoResult
                {
                    Path = fullPath,
                    Name = dirInfo.Name,
                    IsDirectory = true,
                    Size = 0,
                    CreatedAt = dirInfo.CreationTimeUtc,
                    LastModified = dirInfo.LastWriteTimeUtc,
                    LastAccessed = dirInfo.LastAccessTimeUtc
                });
            }
            else
            {
                return Task.FromResult<Result<FileInfoResult>>(Error.NotFound($"Path not found: {fullPath}"));
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get info: {Path}", fullPath);
            return Task.FromResult<Result<FileInfoResult>>(Error.Internal($"Failed to get info: {ex.Message}"));
        }
    }

    /// <summary>
    /// Search for files.
    /// </summary>
    [PluginAction("search", "Search for files", RiskLevel.Low)]
    public Task<Result<SearchResult>> SearchAsync(
        SearchInput input,
        CancellationToken ct = default)
    {
        var pathValidation = ValidatePath(input.Path, requireExists: true);
        if (pathValidation.IsFailure)
            return Task.FromResult<Result<SearchResult>>(pathValidation.Error);

        var fullPath = Path.GetFullPath(input.Path);

        try
        {
            var searchOption = input.Recursive
                ? SearchOption.AllDirectories
                : SearchOption.TopDirectoryOnly;

            var files = Directory.EnumerateFiles(fullPath, input.Pattern, searchOption)
                .Take(input.MaxResults)
                .Select(f =>
                {
                    var info = new FileInfo(f);
                    return new FileSystemEntry
                    {
                        Path = f,
                        Name = info.Name,
                        IsDirectory = false,
                        Size = info.Length,
                        LastModified = info.LastWriteTimeUtc
                    };
                })
                .ToArray();

            return Task.FromResult<Result<SearchResult>>(new SearchResult
            {
                Path = fullPath,
                Pattern = input.Pattern,
                Matches = files,
                TotalCount = files.Length
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to search: {Path}", fullPath);
            return Task.FromResult<Result<SearchResult>>(Error.Internal($"Failed to search: {ex.Message}"));
        }
    }

    /// <summary>
    /// Calculate file hash.
    /// </summary>
    [PluginAction("hash_file", "Calculate file hash", RiskLevel.Low)]
    public async Task<Result<HashResult>> HashFileAsync(
        HashInput input,
        CancellationToken ct = default)
    {
        var pathValidation = ValidatePath(input.Path, requireExists: true);
        if (pathValidation.IsFailure)
            return pathValidation.Error;

        var fullPath = Path.GetFullPath(input.Path);

        try
        {
            if (!File.Exists(fullPath))
                return Error.NotFound($"File not found: {fullPath}");

            await using var stream = File.OpenRead(fullPath);

#pragma warning disable CA5351, CA5350 // File hash computation is a legitimate use case
            using var hasher = input.Algorithm.ToUpperInvariant() switch
            {
                "MD5" => (HashAlgorithm)MD5.Create(),
                "SHA1" => SHA1.Create(),
                "SHA512" => SHA512.Create(),
                _ => SHA256.Create()
            };
#pragma warning restore CA5351, CA5350

            var hash = await hasher.ComputeHashAsync(stream, ct);
            var hashString = Convert.ToHexString(hash).ToLowerInvariant();

            return new HashResult
            {
                Path = fullPath,
                Algorithm = input.Algorithm.ToUpperInvariant(),
                Hash = hashString
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to hash file: {Path}", fullPath);
            return Error.Internal($"Failed to hash file: {ex.Message}");
        }
    }

    private Result<Unit> ValidatePath(string path, bool requireExists)
    {
        if (string.IsNullOrWhiteSpace(path))
            return Error.Validation("Path is required");

        var fullPath = Path.GetFullPath(path);

        // Check if path is within allowed paths (if any are configured)
        if (_allowedPaths.Count > 0)
        {
            var isAllowed = _allowedPaths.Any(allowed =>
                fullPath.StartsWith(allowed, StringComparison.OrdinalIgnoreCase));

            if (!isAllowed)
                return Error.Forbidden($"Path is not in allowed directories: {fullPath}");
        }

        // Check for path traversal attempts
        if (path.Contains(".."))
        {
            var normalized = Path.GetFullPath(path);
            if (normalized != fullPath)
                return Error.Forbidden("Path traversal detected");
        }

        if (requireExists && !File.Exists(fullPath) && !Directory.Exists(fullPath))
            return Error.NotFound($"Path not found: {fullPath}");

        return Result.Success();
    }

    private static Encoding GetEncoding(string? encoding)
    {
        return encoding?.ToLowerInvariant() switch
        {
            "ascii" => Encoding.ASCII,
            "utf-32" => Encoding.UTF32,
            "unicode" => Encoding.Unicode,
            _ => Encoding.UTF8
        };
    }

    public override Task<Result<Unit>> ShutdownAsync(CancellationToken ct = default)
    {
        _logger.LogInformation("FileSystem plugin shutting down");
        return Task.FromResult(Result.Success());
    }
}

#region Input/Output Models

public sealed record ReadFileInput
{
    public required string Path { get; init; }
    public bool Binary { get; init; }
    public string? Encoding { get; init; }
}

public sealed record ReadFileResult
{
    public required string Path { get; init; }
    public required string Content { get; init; }
    public long Size { get; init; }
    public DateTimeOffset LastModified { get; init; }
    public bool IsBinary { get; init; }
}

public sealed record WriteFileInput
{
    public required string Path { get; init; }
    public required string Content { get; init; }
    public bool Binary { get; init; }
    public bool Append { get; init; }
    public bool CreateDirectory { get; init; } = true;
    public string? Encoding { get; init; }
}

public sealed record WriteFileResult
{
    public required string Path { get; init; }
    public long Size { get; init; }
    public bool Created { get; init; }
}

public sealed record DeleteInput
{
    public required string Path { get; init; }
}

public sealed record DeleteResult
{
    public required string Path { get; init; }
    public bool Deleted { get; init; }
}

public sealed record CopyInput
{
    public required string Source { get; init; }
    public required string Destination { get; init; }
    public bool Overwrite { get; init; }
}

public sealed record CopyResult
{
    public required string Source { get; init; }
    public required string Destination { get; init; }
    public long Size { get; init; }
}

public sealed record MoveInput
{
    public required string Source { get; init; }
    public required string Destination { get; init; }
    public bool Overwrite { get; init; }
}

public sealed record MoveResult
{
    public required string Source { get; init; }
    public required string Destination { get; init; }
}

public sealed record ListDirectoryInput
{
    public required string Path { get; init; }
    public string? Pattern { get; init; }
    public bool Recursive { get; init; }
    public bool IncludeFiles { get; init; } = true;
    public bool IncludeDirectories { get; init; } = true;
}

public sealed record ListDirectoryResult
{
    public required string Path { get; init; }
    public required FileSystemEntry[] Entries { get; init; }
    public int TotalCount { get; init; }
}

public sealed record FileSystemEntry
{
    public required string Path { get; init; }
    public required string Name { get; init; }
    public bool IsDirectory { get; init; }
    public long Size { get; init; }
    public DateTimeOffset LastModified { get; init; }
}

public sealed record CreateDirectoryInput
{
    public required string Path { get; init; }
}

public sealed record CreateDirectoryResult
{
    public required string Path { get; init; }
    public bool Created { get; init; }
}

public sealed record DeleteDirectoryInput
{
    public required string Path { get; init; }
    public bool Recursive { get; init; }
}

public sealed record GetInfoInput
{
    public required string Path { get; init; }
}

public sealed record FileInfoResult
{
    public required string Path { get; init; }
    public required string Name { get; init; }
    public bool IsDirectory { get; init; }
    public long Size { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset LastModified { get; init; }
    public DateTimeOffset LastAccessed { get; init; }
    public string? Extension { get; init; }
    public bool IsReadOnly { get; init; }
}

public sealed record SearchInput
{
    public required string Path { get; init; }
    public required string Pattern { get; init; }
    public bool Recursive { get; init; } = true;
    public int MaxResults { get; init; } = 1000;
}

public sealed record SearchResult
{
    public required string Path { get; init; }
    public required string Pattern { get; init; }
    public required FileSystemEntry[] Matches { get; init; }
    public int TotalCount { get; init; }
}

public sealed record HashInput
{
    public required string Path { get; init; }
    public string Algorithm { get; init; } = "SHA256";
}

public sealed record HashResult
{
    public required string Path { get; init; }
    public required string Algorithm { get; init; }
    public required string Hash { get; init; }
}

#endregion
