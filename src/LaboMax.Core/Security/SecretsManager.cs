using LaboMax.Shared;
using LaboMax.Shared.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;

namespace LaboMax.Core.Security;

/// <summary>
/// DPAPI-based secrets manager for Windows.
/// </summary>
/// <remarks>
/// Architecture: Uses Windows DPAPI for secure secret storage.
/// Thread Safety: Thread-safe.
/// </remarks>
[SupportedOSPlatform("windows")]
public sealed class DpapiSecretsManager : ISecretsManager
{
    private readonly ILogger<DpapiSecretsManager> _logger;
    private readonly SecurityOptions _options;
    private readonly string _secretsDirectory;
    private readonly SemaphoreSlim _lock = new(1, 1);

    public DpapiSecretsManager(
        ILogger<DpapiSecretsManager> logger,
        IOptions<SecurityOptions> options)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _options = options?.Value ?? throw new ArgumentNullException(nameof(options));

        _secretsDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "LaboMax",
            "secrets");

        EnsureSecretsDirectory();
    }

    private void EnsureSecretsDirectory()
    {
        if (!Directory.Exists(_secretsDirectory))
        {
            Directory.CreateDirectory(_secretsDirectory);
            _logger.LogInformation("Created secrets directory: {Path}", _secretsDirectory);
        }
    }

    /// <inheritdoc />
    public async Task<Result<string>> GetSecretAsync(string key, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var filePath = GetSecretFilePath(key);
            if (!File.Exists(filePath))
            {
                return Error.NotFound($"Secret '{key}' not found");
            }

            var encryptedBytes = await File.ReadAllBytesAsync(filePath, ct).ConfigureAwait(false);
            var decryptedBytes = ProtectedData.Unprotect(
                encryptedBytes,
                GetEntropy(key),
                DataProtectionScope.CurrentUser);

            var secret = Encoding.UTF8.GetString(decryptedBytes);
            _logger.LogDebug("Retrieved secret: {Key}", key);

            return secret;
        }
        catch (CryptographicException ex)
        {
            _logger.LogError(ex, "Failed to decrypt secret: {Key}", key);
            return Error.Internal($"Failed to decrypt secret '{key}'");
        }
        catch (IOException ex)
        {
            _logger.LogError(ex, "Failed to read secret file: {Key}", key);
            return Error.Internal($"Failed to read secret '{key}'");
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <inheritdoc />
    public async Task<Result<Unit>> SetSecretAsync(
        string key,
        string value,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(value);

        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var valueBytes = Encoding.UTF8.GetBytes(value);
            var encryptedBytes = ProtectedData.Protect(
                valueBytes,
                GetEntropy(key),
                DataProtectionScope.CurrentUser);

            var filePath = GetSecretFilePath(key);
            await File.WriteAllBytesAsync(filePath, encryptedBytes, ct).ConfigureAwait(false);

            _logger.LogInformation("Stored secret: {Key}", key);
            return Result.Success();
        }
        catch (CryptographicException ex)
        {
            _logger.LogError(ex, "Failed to encrypt secret: {Key}", key);
            return Error.Internal($"Failed to encrypt secret '{key}'");
        }
        catch (IOException ex)
        {
            _logger.LogError(ex, "Failed to write secret file: {Key}", key);
            return Error.Internal($"Failed to write secret '{key}'");
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <inheritdoc />
    public async Task<Result<Unit>> DeleteSecretAsync(string key, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var filePath = GetSecretFilePath(key);
            if (File.Exists(filePath))
            {
                // Securely delete by overwriting
                var fileInfo = new FileInfo(filePath);
                var length = fileInfo.Length;
                await using (var stream = new FileStream(filePath, FileMode.Open, FileAccess.Write))
                {
                    var zeros = new byte[length];
                    RandomNumberGenerator.Fill(zeros);
                    await stream.WriteAsync(zeros, ct).ConfigureAwait(false);
                }

                File.Delete(filePath);
                _logger.LogInformation("Deleted secret: {Key}", key);
            }

            return Result.Success();
        }
        catch (IOException ex)
        {
            _logger.LogError(ex, "Failed to delete secret: {Key}", key);
            return Error.Internal($"Failed to delete secret '{key}'");
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <inheritdoc />
    public Task<Result<IReadOnlyList<string>>> ListSecretsAsync(CancellationToken ct = default)
    {
        try
        {
            var files = Directory.GetFiles(_secretsDirectory, "*.secret");
            var keys = files
                .Select(f => Path.GetFileNameWithoutExtension(f))
                .ToList();

            return Task.FromResult(Result.Success<IReadOnlyList<string>>(keys));
        }
        catch (IOException ex)
        {
            _logger.LogError(ex, "Failed to list secrets");
            return Task.FromResult<Result<IReadOnlyList<string>>>(
                Error.Internal("Failed to list secrets"));
        }
    }

    private string GetSecretFilePath(string key)
    {
        // Sanitize key for filesystem
        var safeKey = Convert.ToBase64String(Encoding.UTF8.GetBytes(key))
            .Replace('/', '_')
            .Replace('+', '-')
            .Replace('=', '.');

        return Path.Combine(_secretsDirectory, $"{safeKey}.secret");
    }

    private static byte[] GetEntropy(string key)
    {
        // Additional entropy based on key name
        return SHA256.HashData(Encoding.UTF8.GetBytes($"LaboMax.Secret.{key}"));
    }
}

/// <summary>
/// Environment variable-based secrets manager (fallback for non-Windows).
/// </summary>
public sealed class EnvironmentSecretsManager : ISecretsManager
{
    private readonly ILogger<EnvironmentSecretsManager> _logger;
    private const string SecretPrefix = "LABOMAX_SECRET_";

    public EnvironmentSecretsManager(ILogger<EnvironmentSecretsManager> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public Task<Result<string>> GetSecretAsync(string key, CancellationToken ct = default)
    {
        var envKey = SecretPrefix + key.ToUpperInvariant().Replace('.', '_');
        var value = Environment.GetEnvironmentVariable(envKey);

        if (string.IsNullOrEmpty(value))
        {
            return Task.FromResult<Result<string>>(
                Error.NotFound($"Secret '{key}' not found in environment"));
        }

        return Task.FromResult(Result.Success(value));
    }

    public Task<Result<Unit>> SetSecretAsync(string key, string value, CancellationToken ct = default)
    {
        var envKey = SecretPrefix + key.ToUpperInvariant().Replace('.', '_');
        Environment.SetEnvironmentVariable(envKey, value, EnvironmentVariableTarget.User);
        _logger.LogInformation("Set environment secret: {Key}", key);
        return Task.FromResult(Result.Success());
    }

    public Task<Result<Unit>> DeleteSecretAsync(string key, CancellationToken ct = default)
    {
        var envKey = SecretPrefix + key.ToUpperInvariant().Replace('.', '_');
        Environment.SetEnvironmentVariable(envKey, null, EnvironmentVariableTarget.User);
        _logger.LogInformation("Deleted environment secret: {Key}", key);
        return Task.FromResult(Result.Success());
    }

    public Task<Result<IReadOnlyList<string>>> ListSecretsAsync(CancellationToken ct = default)
    {
        var envVars = Environment.GetEnvironmentVariables();
        var secrets = new List<string>();

        foreach (var key in envVars.Keys.Cast<string>())
        {
            if (key.StartsWith(SecretPrefix, StringComparison.OrdinalIgnoreCase))
            {
                var secretKey = key[SecretPrefix.Length..].ToLowerInvariant().Replace('_', '.');
                secrets.Add(secretKey);
            }
        }

        return Task.FromResult(Result.Success<IReadOnlyList<string>>(secrets));
    }
}
