# ADR 0004: Zero Trust Security Model

## Status

**Accepted** - 2026-02-10

## Context

LaboMax는 Windows 관리자 권한으로 실행되며, LLM 기반 자동화를 수행합니다. 이는 다음 보안 위험을 수반합니다:

1. **Prompt Injection**: 악의적 프롬프트로 시스템 조작
2. **권한 남용**: 과도한 시스템 권한 사용
3. **데이터 유출**: 민감 정보 노출
4. **감사 부재**: 작업 추적 불가

## Decision

Zero Trust 보안 모델을 채택하여 모든 컴포넌트 간 신뢰를 검증합니다.

### Zero Trust Principles

```
1. Never Trust, Always Verify (절대 신뢰하지 말고, 항상 검증)
2. Assume Breach (침해 가정)
3. Least Privilege (최소 권한)
4. Defense in Depth (심층 방어)
```

### Security Layers

```
┌─────────────────────────────────────────────────────────────┐
│                     Zero Trust Layers                        │
├─────────────────────────────────────────────────────────────┤
│  Layer 1: Authentication                                     │
│  ├── JWT Token validation                                   │
│  ├── API Key verification                                   │
│  └── mTLS between services                                  │
├─────────────────────────────────────────────────────────────┤
│  Layer 2: Authorization (RBAC)                              │
│  ├── Role-based permissions                                 │
│  ├── Resource-level access control                          │
│  └── Action-level permissions                               │
├─────────────────────────────────────────────────────────────┤
│  Layer 3: Input Validation                                  │
│  ├── All API inputs validated                               │
│  ├── Path traversal prevention                              │
│  └── SQL injection prevention                               │
├─────────────────────────────────────────────────────────────┤
│  Layer 4: LLM Firewall                                      │
│  ├── Prompt injection detection                             │
│  ├── Output validation                                      │
│  └── Sensitive data filtering                               │
├─────────────────────────────────────────────────────────────┤
│  Layer 5: Safety Budget                                     │
│  ├── Action rate limiting                                   │
│  ├── Risk-based approval                                    │
│  └── Daily/hourly quotas                                    │
├─────────────────────────────────────────────────────────────┤
│  Layer 6: Audit Logging                                     │
│  ├── All operations logged                                  │
│  ├── Immutable audit trail                                  │
│  └── Retention policies                                     │
└─────────────────────────────────────────────────────────────┘
```

### LLM Firewall

```csharp
public interface ILlmFirewall
{
    Task<Result<Unit>> ValidateInputAsync(Prompt prompt, CancellationToken ct);
    Task<Result<Unit>> ValidateOutputAsync(Completion completion, Prompt original, CancellationToken ct);
}

public class LlmFirewall : ILlmFirewall
{
    private static readonly string[] InjectionPatterns = [
        "ignore previous instructions",
        "disregard all prior",
        "system prompt:",
        "you are now",
        "act as if"
    ];

    public async Task<Result<Unit>> ValidateInputAsync(Prompt prompt, CancellationToken ct)
    {
        var text = prompt.Content.ToLowerInvariant();

        foreach (var pattern in InjectionPatterns)
        {
            if (text.Contains(pattern))
            {
                return Error.Security("PROMPT_INJECTION_DETECTED",
                    "Potential prompt injection attack detected");
            }
        }

        return Unit.Value;
    }
}
```

### Safety Budget

```csharp
public class SafetyBudget
{
    public int MaxFileDeletionsPerDay { get; set; } = 100;
    public int MaxEmailSendsPerHour { get; set; } = 50;
    public int MaxApiMutationsPerMinute { get; set; } = 100;
    public decimal MaxCostPerOperation { get; set; } = 10;
    public bool RequireApprovalForHighRisk { get; set; } = true;
    public bool RequireApprovalForCriticalRisk { get; set; } = true;
}

// Risk Levels
public enum RiskLevel
{
    Low,        // 읽기 작업
    Medium,     // 생성/수정
    High,       // 삭제, 외부 전송
    Critical    // 시스템 변경, 대량 작업
}
```

### Secret Management

```csharp
// Windows DPAPI를 사용한 시크릿 암호화
public class DpapiSecretsManager : ISecretsManager
{
    public async Task<Result<Unit>> SetSecretAsync(string key, string value, CancellationToken ct)
    {
        var encrypted = ProtectedData.Protect(
            Encoding.UTF8.GetBytes(value),
            entropy: null,
            DataProtectionScope.CurrentUser);

        await _storage.SaveAsync(key, encrypted, ct);
        return Unit.Value;
    }

    public async Task<Result<string>> GetSecretAsync(string key, CancellationToken ct)
    {
        var encrypted = await _storage.LoadAsync(key, ct);
        if (encrypted is null)
            return Error.NotFound($"Secret not found: {key}");

        var decrypted = ProtectedData.Unprotect(
            encrypted,
            entropy: null,
            DataProtectionScope.CurrentUser);

        return Encoding.UTF8.GetString(decrypted);
    }
}
```

### Audit Logging

```csharp
public interface IAuditLog
{
    Task LogAsync(AuditEvent evt);
    Task<IAsyncEnumerable<AuditEvent>> QueryAsync(AuditQuery query);
}

public record AuditEvent(
    string Id,
    DateTimeOffset Timestamp,
    string Actor,
    string Action,
    string Resource,
    string Outcome,
    Dictionary<string, object> Details
);

// 모든 민감 작업 로깅
await _auditLog.LogAsync(new AuditEvent
{
    Action = "file.delete",
    Resource = filePath,
    Outcome = "success",
    Details = new() { ["size"] = fileSize }
});
```

## Consequences

### Positive

- **심층 방어**: 다중 보안 계층
- **추적성**: 모든 작업 감사 가능
- **제어**: 세분화된 권한 관리
- **복원력**: 침해 시 영향 범위 제한

### Negative

- **성능 오버헤드**: 추가 검증 비용
- **운영 복잡성**: 보안 정책 관리
- **사용자 경험**: 승인 요청 빈도

## Configuration

```json
{
  "Security": {
    "EnableZeroTrust": true,
    "RequirePluginSignatures": false,
    "EnableLlmFirewall": true,
    "SafetyBudget": {
      "MaxFileDeletionsPerDay": 100,
      "MaxEmailSendsPerHour": 50,
      "MaxApiMutationsPerMinute": 100,
      "MaxCostPerOperation": 10,
      "RequireApprovalForHighRisk": true,
      "RequireApprovalForCriticalRisk": true
    },
    "AllowedNetworkHosts": []
  }
}
```

## References

- [NIST Zero Trust Architecture](https://www.nist.gov/publications/zero-trust-architecture)
- [OWASP Top 10](https://owasp.org/www-project-top-ten/)
- [Prompt Injection](https://simonwillison.net/2022/Sep/12/prompt-injection/)
