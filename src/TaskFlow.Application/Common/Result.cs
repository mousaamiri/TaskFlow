using System.Reflection;

namespace TaskFlow.Application.Common;

/// <summary>Categories of expected failures, mapped to HTTP status codes by the API.</summary>
public enum ErrorType
{
    Validation,
    NotFound,
    Conflict,
    PreconditionFailed,
    PreconditionRequired,
}

/// <summary>An expected failure with a stable code.</summary>
public sealed record Error(ErrorType Type, string Code, string Message)
{
    public static Error Validation(string code, string message) => new(ErrorType.Validation, code, message);

    public static Error NotFound(string code, string message) => new(ErrorType.NotFound, code, message);

    public static Error Conflict(string code, string message) => new(ErrorType.Conflict, code, message);

    public static Error PreconditionFailed(string code, string message) =>
        new(ErrorType.PreconditionFailed, code, message);

    public static Error PreconditionRequired(string code, string message) =>
        new(ErrorType.PreconditionRequired, code, message);
}

/// <summary>Outcome of an operation without a value.</summary>
public class Result
{
    protected Result(Error? error)
    {
        Error = error;
    }

    public bool IsSuccess => Error is null;

    public Error? Error { get; }

    public static Result Success() => new(null);

    public static Result Failure(Error error) => new(error);

    public static Result WithErrors(Error[] errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        return errors.Length == 0 ? Success() : Failure(errors[0]);
    }

    public static implicit operator Result(Error error) => Failure(error);

    /// <summary>
    /// Builds the failed outcome of the response type a pipeline request declares, so a behavior can
    /// reject a request without knowing whether it holds a <see cref="Result"/> or a
    /// <see cref="Result{T}"/>. Both response types expose a static <c>Failure(Error)</c>; the lookup
    /// below runs once per response type and every later call is a direct delegate.
    /// </summary>
    internal static TResponse Failed<TResponse>(Error error)
        where TResponse : Result =>
        FailureFactory<TResponse>.Create(error);

    /// <summary>Caches the delegate that builds the failure of each closed response type.</summary>
    private static class FailureFactory<TResponse>
        where TResponse : Result
    {
        internal static readonly Func<Error, TResponse> Create =
            (Func<Error, TResponse>)Delegate.CreateDelegate(
                typeof(Func<Error, TResponse>),
                typeof(TResponse).GetMethod(
                    nameof(Result.Failure),
                    BindingFlags.Public | BindingFlags.Static,
                    [typeof(Error)])
                ?? throw new InvalidOperationException(
                    $"'{typeof(TResponse)}' does not expose a static Failure(Error) method."));
    }
}

/// <summary>Outcome of an operation with a value on success.</summary>
public sealed class Result<T> : Result
{
    private readonly T? _value;

    private Result(T value)
        : base(null)
    {
        _value = value;
    }

    private Result(Error error)
        : base(error)
    {
    }

    public T Value => IsSuccess
        ? _value!
        : throw new InvalidOperationException("A failed result has no value.");

    public static Result<T> Success(T value) => new(value);

    public static new Result<T> Failure(Error error) => new(error);

    public new static Result<T> WithErrors(Error[] errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        return errors.Length == 0 ? Success(default!) : Failure(errors[0]);
    }

    public static implicit operator Result<T>(T value) => Success(value);

    public static implicit operator Result<T>(Error error) => Failure(error);
}
