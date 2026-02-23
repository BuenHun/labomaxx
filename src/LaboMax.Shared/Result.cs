namespace LaboMax.Shared;

/// <summary>
/// Represents the outcome of an operation that can either succeed with a value or fail with an error.
/// </summary>
/// <typeparam name="T">The type of the success value.</typeparam>
/// <remarks>
/// Architecture: Result Pattern for expected failures (not exceptions).
/// Thread Safety: Immutable, thread-safe.
/// </remarks>
public readonly struct Result<T> : IEquatable<Result<T>>
{
    private readonly T? _value;
    private readonly Error? _error;

    private Result(T value)
    {
        _value = value;
        _error = null;
        IsSuccess = true;
    }

    private Result(Error error)
    {
        _value = default;
        _error = error;
        IsSuccess = false;
    }

    /// <summary>
    /// Gets a value indicating whether the operation succeeded.
    /// </summary>
    public bool IsSuccess { get; }

    /// <summary>
    /// Gets a value indicating whether the operation failed.
    /// </summary>
    public bool IsFailure => !IsSuccess;

    /// <summary>
    /// Gets the success value. Throws if the result is a failure.
    /// </summary>
    /// <exception cref="InvalidOperationException">Thrown when accessing Value on a failed result.</exception>
    public T Value => IsSuccess
        ? _value!
        : throw new InvalidOperationException($"Cannot access Value on a failed result. Error: {_error}");

    /// <summary>
    /// Gets the error. Throws if the result is a success.
    /// </summary>
    /// <exception cref="InvalidOperationException">Thrown when accessing Error on a successful result.</exception>
    public Error Error => IsFailure
        ? _error!
        : throw new InvalidOperationException("Cannot access Error on a successful result.");

    /// <summary>
    /// Creates a successful result with the specified value.
    /// </summary>
    public static Result<T> Success(T value) => new(value);

    /// <summary>
    /// Creates a failed result with the specified error.
    /// </summary>
    public static Result<T> Failure(Error error) => new(error);

    /// <summary>
    /// Implicitly converts a value to a successful result.
    /// </summary>
    public static implicit operator Result<T>(T value) => Success(value);

    /// <summary>
    /// Implicitly converts an error to a failed result.
    /// </summary>
    public static implicit operator Result<T>(Error error) => Failure(error);

    /// <summary>
    /// Matches the result to one of two functions based on success or failure.
    /// </summary>
    public TResult Match<TResult>(Func<T, TResult> onSuccess, Func<Error, TResult> onFailure)
    {
        ArgumentNullException.ThrowIfNull(onSuccess);
        ArgumentNullException.ThrowIfNull(onFailure);

        return IsSuccess ? onSuccess(_value!) : onFailure(_error!);
    }

    /// <summary>
    /// Maps the success value to a new result using the specified function.
    /// </summary>
    public Result<TNew> Map<TNew>(Func<T, TNew> mapper)
    {
        ArgumentNullException.ThrowIfNull(mapper);

        return IsSuccess
            ? Result<TNew>.Success(mapper(_value!))
            : Result<TNew>.Failure(_error!);
    }

    /// <summary>
    /// Maps the success value to a new result using the specified async function.
    /// </summary>
    public async Task<Result<TNew>> MapAsync<TNew>(Func<T, Task<TNew>> mapper)
    {
        ArgumentNullException.ThrowIfNull(mapper);

        return IsSuccess
            ? Result<TNew>.Success(await mapper(_value!).ConfigureAwait(false))
            : Result<TNew>.Failure(_error!);
    }

    /// <summary>
    /// Binds the success value to a new result using the specified function.
    /// </summary>
    public Result<TNew> Bind<TNew>(Func<T, Result<TNew>> binder)
    {
        ArgumentNullException.ThrowIfNull(binder);

        return IsSuccess ? binder(_value!) : Result<TNew>.Failure(_error!);
    }

    /// <summary>
    /// Binds the success value to a new result using the specified async function.
    /// </summary>
    public async Task<Result<TNew>> BindAsync<TNew>(Func<T, Task<Result<TNew>>> binder)
    {
        ArgumentNullException.ThrowIfNull(binder);

        return IsSuccess
            ? await binder(_value!).ConfigureAwait(false)
            : Result<TNew>.Failure(_error!);
    }

    /// <summary>
    /// Gets the value or a default if the result is a failure.
    /// </summary>
    public T GetValueOrDefault(T defaultValue = default!) =>
        IsSuccess ? _value! : defaultValue;

    /// <summary>
    /// Gets the value or executes a fallback function if the result is a failure.
    /// </summary>
    public T GetValueOrElse(Func<Error, T> fallback)
    {
        ArgumentNullException.ThrowIfNull(fallback);
        return IsSuccess ? _value! : fallback(_error!);
    }

    /// <summary>
    /// Executes an action if the result is successful.
    /// </summary>
    public Result<T> OnSuccess(Action<T> action)
    {
        ArgumentNullException.ThrowIfNull(action);

        if (IsSuccess)
        {
            action(_value!);
        }

        return this;
    }

    /// <summary>
    /// Executes an action if the result is a failure.
    /// </summary>
    public Result<T> OnFailure(Action<Error> action)
    {
        ArgumentNullException.ThrowIfNull(action);

        if (IsFailure)
        {
            action(_error!);
        }

        return this;
    }

    public bool Equals(Result<T> other)
    {
        if (IsSuccess != other.IsSuccess)
        {
            return false;
        }

        return IsSuccess
            ? EqualityComparer<T>.Default.Equals(_value, other._value)
            : _error!.Equals(other._error);
    }

    public override bool Equals(object? obj) =>
        obj is Result<T> other && Equals(other);

    public override int GetHashCode() =>
        IsSuccess
            ? HashCode.Combine(true, _value)
            : HashCode.Combine(false, _error);

    public static bool operator ==(Result<T> left, Result<T> right) =>
        left.Equals(right);

    public static bool operator !=(Result<T> left, Result<T> right) =>
        !left.Equals(right);

    public override string ToString() =>
        IsSuccess
            ? $"Success({_value})"
            : $"Failure({_error})";
}

/// <summary>
/// Provides static factory methods for creating Result instances.
/// </summary>
public static class Result
{
    /// <summary>
    /// Creates a successful result with the specified value.
    /// </summary>
    public static Result<T> Success<T>(T value) => Result<T>.Success(value);

    /// <summary>
    /// Creates a failed result with the specified error.
    /// </summary>
    public static Result<T> Failure<T>(Error error) => Result<T>.Failure(error);

    /// <summary>
    /// Creates a successful result with no value (Unit).
    /// </summary>
    public static Result<Unit> Success() => Result<Unit>.Success(Unit.Value);

    /// <summary>
    /// Creates a failed result with no value type (Unit).
    /// </summary>
    public static Result<Unit> Failure(Error error) => Result<Unit>.Failure(error);

    /// <summary>
    /// Combines multiple results into a single result containing all values.
    /// </summary>
    public static Result<(T1, T2)> Combine<T1, T2>(Result<T1> result1, Result<T2> result2)
    {
        if (result1.IsFailure)
        {
            return Result<(T1, T2)>.Failure(result1.Error);
        }

        if (result2.IsFailure)
        {
            return Result<(T1, T2)>.Failure(result2.Error);
        }

        return Result<(T1, T2)>.Success((result1.Value, result2.Value));
    }

    /// <summary>
    /// Tries to execute an action and returns a Result.
    /// </summary>
    public static Result<T> Try<T>(Func<T> action, Func<Exception, Error>? errorMapper = null)
    {
        ArgumentNullException.ThrowIfNull(action);

        try
        {
            return Result<T>.Success(action());
        }
        catch (Exception ex)
        {
            var error = errorMapper?.Invoke(ex) ?? Error.FromException(ex);
            return Result<T>.Failure(error);
        }
    }

    /// <summary>
    /// Tries to execute an async action and returns a Result.
    /// </summary>
    public static async Task<Result<T>> TryAsync<T>(
        Func<Task<T>> action,
        Func<Exception, Error>? errorMapper = null)
    {
        ArgumentNullException.ThrowIfNull(action);

        try
        {
            return Result<T>.Success(await action().ConfigureAwait(false));
        }
        catch (Exception ex)
        {
            var error = errorMapper?.Invoke(ex) ?? Error.FromException(ex);
            return Result<T>.Failure(error);
        }
    }
}

/// <summary>
/// Represents a void/unit type for results that don't return a value.
/// </summary>
public readonly struct Unit : IEquatable<Unit>
{
    /// <summary>
    /// Gets the singleton Unit value.
    /// </summary>
    public static readonly Unit Value = new();

    public bool Equals(Unit other) => true;

    public override bool Equals(object? obj) => obj is Unit;

    public override int GetHashCode() => 0;

    public static bool operator ==(Unit left, Unit right) => true;

    public static bool operator !=(Unit left, Unit right) => false;

    public override string ToString() => "()";
}
