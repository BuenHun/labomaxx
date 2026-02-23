using LaboMax.Shared;
using LaboMax.Shared.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace LaboMax.Core.Security;

/// <summary>
/// Zero Trust security validator for all operations.
/// </summary>
/// <remarks>
/// Architecture: Implements Zero Trust principles - never trust, always verify.
/// Every request must be authenticated, authorized, and validated.
/// Thread Safety: Thread-safe.
/// </remarks>
public sealed class ZeroTrustValidator : IZeroTrustValidator
{
    private readonly ILogger<ZeroTrustValidator> _logger;
    private readonly SecurityOptions _options;
    private readonly Dictionary<string, ComponentRegistration> _registeredComponents = new();
    private readonly SemaphoreSlim _registrationLock = new(1, 1);

    public ZeroTrustValidator(
        ILogger<ZeroTrustValidator> logger,
        IOptions<SecurityOptions> options)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
    }

    /// <summary>
    /// Validates a component's identity using certificate or token.
    /// </summary>
    public async Task<Result<ComponentIdentity>> ValidateComponentAsync(
        string componentId,
        byte[]? certificate,
        string? token,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(componentId))
        {
            return Error.Validation("Component ID is required");
        }

        // Check if component is registered
        await _registrationLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!_registeredComponents.TryGetValue(componentId, out var registration))
            {
                _logger.LogWarning("Unknown component attempted connection: {ComponentId}", componentId);
                return Error.Unauthorized($"Component '{componentId}' is not registered");
            }

            // Validate based on authentication method
            if (_options.UseMtls && certificate is not null)
            {
                return ValidateWithCertificate(componentId, certificate, registration);
            }

            if (token is not null)
            {
                return ValidateWithToken(componentId, token, registration);
            }

            return Error.Unauthorized("No valid authentication credentials provided");
        }
        finally
        {
            _registrationLock.Release();
        }
    }

    /// <summary>
    /// Registers a component for Zero Trust validation.
    /// </summary>
    public async Task<Result<Unit>> RegisterComponentAsync(
        ComponentRegistration registration,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(registration);

        await _registrationLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_registeredComponents.ContainsKey(registration.ComponentId))
            {
                _logger.LogWarning(
                    "Component already registered: {ComponentId}",
                    registration.ComponentId);
                return Error.Conflict($"Component '{registration.ComponentId}' already registered");
            }

            _registeredComponents[registration.ComponentId] = registration;
            _logger.LogInformation(
                "Registered component: {ComponentId} ({Type})",
                registration.ComponentId,
                registration.ComponentType);

            return Result.Success();
        }
        finally
        {
            _registrationLock.Release();
        }
    }

    /// <summary>
    /// Unregisters a component.
    /// </summary>
    public async Task<Result<Unit>> UnregisterComponentAsync(
        string componentId,
        CancellationToken ct = default)
    {
        await _registrationLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_registeredComponents.Remove(componentId))
            {
                _logger.LogInformation("Unregistered component: {ComponentId}", componentId);
                return Result.Success();
            }

            return Error.NotFound($"Component '{componentId}' not found");
        }
        finally
        {
            _registrationLock.Release();
        }
    }

    /// <summary>
    /// Validates that a component has permission to perform an action.
    /// </summary>
    public Task<Result<Unit>> ValidatePermissionAsync(
        ComponentIdentity identity,
        string action,
        string resource,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(identity);

        // Get component registration
        if (!_registeredComponents.TryGetValue(identity.ComponentId, out var registration))
        {
            return Task.FromResult<Result<Unit>>(
                Error.Unauthorized("Component not registered"));
        }

        // Check if action is allowed for this component type
        var isAllowed = IsActionAllowed(registration.ComponentType, action, resource);
        if (!isAllowed)
        {
            _logger.LogWarning(
                "Permission denied: {ComponentId} attempted {Action} on {Resource}",
                identity.ComponentId,
                action,
                resource);

            return Task.FromResult<Result<Unit>>(
                Error.Forbidden($"Action '{action}' not allowed for component type '{registration.ComponentType}'"));
        }

        return Task.FromResult(Result.Success());
    }

    /// <summary>
    /// Generates a secure token for component authentication.
    /// </summary>
    public Task<Result<string>> GenerateComponentTokenAsync(
        string componentId,
        TimeSpan validity,
        CancellationToken ct = default)
    {
        var payload = new
        {
            ComponentId = componentId,
            IssuedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            ExpiresAt = DateTimeOffset.UtcNow.Add(validity).ToUnixTimeSeconds(),
            Nonce = Guid.NewGuid().ToString("N")
        };

        var payloadJson = System.Text.Json.JsonSerializer.Serialize(payload);
        var payloadBytes = Encoding.UTF8.GetBytes(payloadJson);
        var payloadBase64 = Convert.ToBase64String(payloadBytes);

        // Sign the payload
        using var hmac = new HMACSHA256(GetTokenSigningKey());
        var signature = hmac.ComputeHash(payloadBytes);
        var signatureBase64 = Convert.ToBase64String(signature);

        var token = $"{payloadBase64}.{signatureBase64}";

        _logger.LogDebug("Generated token for component: {ComponentId}", componentId);
        return Task.FromResult(Result.Success(token));
    }

    private Result<ComponentIdentity> ValidateWithCertificate(
        string componentId,
        byte[] certificateBytes,
        ComponentRegistration registration)
    {
        try
        {
            using var cert = new X509Certificate2(certificateBytes);

            // Verify certificate is valid
            if (cert.NotAfter < DateTime.UtcNow)
            {
                return Error.Unauthorized("Certificate has expired");
            }

            if (cert.NotBefore > DateTime.UtcNow)
            {
                return Error.Unauthorized("Certificate is not yet valid");
            }

            // Verify thumbprint matches registration
            if (!string.Equals(cert.Thumbprint, registration.CertificateThumbprint, StringComparison.OrdinalIgnoreCase))
            {
                _logger.LogWarning(
                    "Certificate thumbprint mismatch for {ComponentId}",
                    componentId);
                return Error.Unauthorized("Certificate thumbprint does not match");
            }

            return new ComponentIdentity
            {
                ComponentId = componentId,
                ComponentType = registration.ComponentType,
                CertificateSubject = cert.Subject,
                AuthenticatedAt = DateTimeOffset.UtcNow,
                AuthenticationMethod = "mTLS"
            };
        }
        catch (CryptographicException ex)
        {
            _logger.LogError(ex, "Failed to validate certificate for {ComponentId}", componentId);
            return Error.Unauthorized("Invalid certificate");
        }
    }

    private Result<ComponentIdentity> ValidateWithToken(
        string componentId,
        string token,
        ComponentRegistration registration)
    {
        var parts = token.Split('.');
        if (parts.Length != 2)
        {
            return Error.Unauthorized("Invalid token format");
        }

        try
        {
            var payloadBase64 = parts[0];
            var signatureBase64 = parts[1];

            var payloadBytes = Convert.FromBase64String(payloadBase64);
            var providedSignature = Convert.FromBase64String(signatureBase64);

            // Verify signature
            using var hmac = new HMACSHA256(GetTokenSigningKey());
            var expectedSignature = hmac.ComputeHash(payloadBytes);

            if (!CryptographicOperations.FixedTimeEquals(expectedSignature, providedSignature))
            {
                _logger.LogWarning("Invalid token signature for {ComponentId}", componentId);
                return Error.Unauthorized("Invalid token signature");
            }

            // Parse and validate payload
            var payloadJson = Encoding.UTF8.GetString(payloadBytes);
            var payload = System.Text.Json.JsonDocument.Parse(payloadJson);

            var tokenComponentId = payload.RootElement.GetProperty("ComponentId").GetString();
            if (!string.Equals(tokenComponentId, componentId, StringComparison.Ordinal))
            {
                return Error.Unauthorized("Token component ID mismatch");
            }

            var expiresAt = payload.RootElement.GetProperty("ExpiresAt").GetInt64();
            if (DateTimeOffset.UtcNow.ToUnixTimeSeconds() > expiresAt)
            {
                return Error.Unauthorized("Token has expired");
            }

            return new ComponentIdentity
            {
                ComponentId = componentId,
                ComponentType = registration.ComponentType,
                AuthenticatedAt = DateTimeOffset.UtcNow,
                AuthenticationMethod = "Token"
            };
        }
        catch (Exception ex) when (ex is FormatException or System.Text.Json.JsonException)
        {
            _logger.LogWarning(ex, "Failed to parse token for {ComponentId}", componentId);
            return Error.Unauthorized("Invalid token");
        }
    }

    private static bool IsActionAllowed(ComponentType componentType, string action, string resource)
    {
        // Define permission matrix based on component type
        return componentType switch
        {
            ComponentType.Core => true, // Core has all permissions
            ComponentType.Worker => action switch
            {
                "execute_step" or "report_status" or "request_work" => true,
                _ => false
            },
            ComponentType.Plugin => action switch
            {
                "execute_action" or "report_result" => true,
                _ => false
            },
            ComponentType.UI => action switch
            {
                "submit_goal" or "get_status" or "cancel_job" or "list_jobs" => true,
                _ => false
            },
            _ => false
        };
    }

    private byte[] GetTokenSigningKey()
    {
        // In production, this would come from secure key storage
        var keyMaterial = $"{_options.TokenSigningKey ?? "LaboMax-Default-Key"}-{Environment.MachineName}";
        return SHA256.HashData(Encoding.UTF8.GetBytes(keyMaterial));
    }
}

/// <summary>
/// Zero Trust validator interface.
/// </summary>
public interface IZeroTrustValidator
{
    Task<Result<ComponentIdentity>> ValidateComponentAsync(
        string componentId,
        byte[]? certificate,
        string? token,
        CancellationToken ct = default);

    Task<Result<Unit>> RegisterComponentAsync(
        ComponentRegistration registration,
        CancellationToken ct = default);

    Task<Result<Unit>> ValidatePermissionAsync(
        ComponentIdentity identity,
        string action,
        string resource,
        CancellationToken ct = default);

    Task<Result<string>> GenerateComponentTokenAsync(
        string componentId,
        TimeSpan validity,
        CancellationToken ct = default);
}

/// <summary>
/// Component registration information.
/// </summary>
public sealed class ComponentRegistration
{
    public required string ComponentId { get; init; }
    public required ComponentType ComponentType { get; init; }
    public string? CertificateThumbprint { get; init; }
    public DateTimeOffset RegisteredAt { get; init; } = DateTimeOffset.UtcNow;
    public Dictionary<string, string> Metadata { get; init; } = new();
}

/// <summary>
/// Validated component identity.
/// </summary>
public sealed class ComponentIdentity
{
    public required string ComponentId { get; init; }
    public required ComponentType ComponentType { get; init; }
    public string? CertificateSubject { get; init; }
    public required DateTimeOffset AuthenticatedAt { get; init; }
    public required string AuthenticationMethod { get; init; }
}

/// <summary>
/// Component types in the system.
/// </summary>
public enum ComponentType
{
    Core,
    Worker,
    Plugin,
    UI
}
