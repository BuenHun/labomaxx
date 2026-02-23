# ADR 0001: Result Monad Pattern for Error Handling

## Status

**Accepted** - 2026-02-01

## Context

LaboMax는 24/7 운영되는 자동화 시스템으로, 안정성이 매우 중요합니다. 전통적인 예외 기반 에러 처리 방식은 다음 문제가 있습니다:

1. **예외는 숨겨진 제어 흐름**: 메서드 시그니처만으로 실패 가능성을 알 수 없음
2. **성능 오버헤드**: 예외 발생 시 스택 추적 비용
3. **누락 가능성**: 예외 처리 누락 시 런타임 크래시
4. **테스트 어려움**: 예외 시나리오 테스트가 복잡

## Decision

모든 비즈니스 로직에서 `Result<T>` 모나드 패턴을 사용합니다.

```csharp
public readonly struct Result<T>
{
    public bool IsSuccess { get; }
    public bool IsFailure => !IsSuccess;
    public T Value { get; }
    public Error Error { get; }

    public static Result<T> Success(T value) => new(true, value, default!);
    public static Result<T> Failure(Error error) => new(false, default!, error);

    public static implicit operator Result<T>(Error error) => Failure(error);
}
```

### 사용 패턴

```csharp
// 반환
public async Task<Result<User>> GetUserAsync(UserId id, CancellationToken ct)
{
    var user = await _db.FindAsync(id, ct);
    if (user is null)
        return Error.NotFound("User not found");
    return user; // 암시적 변환
}

// 소비
var result = await GetUserAsync(id, ct);
if (result.IsFailure)
{
    _logger.LogWarning("Failed: {Error}", result.Error);
    return result.Error; // 전파
}
var user = result.Value;
```

## Consequences

### Positive

- **명시적 실패**: 메서드 시그니처에서 실패 가능성 명확
- **컴파일 타임 안전성**: 에러 처리 강제
- **성능**: 예외 없는 실행 경로
- **테스트 용이성**: 간단한 성공/실패 검증
- **함수형 조합**: Map, Bind, Match 등 조합 가능

### Negative

- **코드 양 증가**: 매 호출마다 결과 확인 필요
- **학습 곡선**: 팀원들의 패턴 학습 필요
- **C# 비표준**: 언어 기본 패턴 아님

## Alternatives Considered

1. **예외만 사용**: 기각 - 숨겨진 제어 흐름 문제
2. **Nullable 반환**: 기각 - 에러 상세 정보 부족
3. **Tuple (success, error)**: 기각 - 타입 안전성 부족

## References

- [Railway Oriented Programming](https://fsharpforfunandprofit.com/rop/)
- [Vladimir Khorikov - Functional C#](https://enterprisecraftsmanship.com/posts/functional-c-handling-failures-input-errors/)
