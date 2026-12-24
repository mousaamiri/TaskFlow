namespace TaskFlow.Application.Common;

/// <summary>Categories of expected failures, mapped to HTTP status codes by the API.</summary>
public enum ErrorType
{
    Validation,
    NotFound,
    Conflict,
    PreconditionFailed,
    PreconditionRequired,
    Unauthorized,
    Forbidden,
    Internal,
}

/// <summary>An expected failure with a stable code.</summary>
public sealed record Error(ErrorType Type, string Code, string Message, string? propertyName = null)
{
    public static Error Validation(string code, string message, string? propertyName = null) => new(ErrorType.Validation, code, message, propertyName);
    public static Error NotFound(string code, string message, string? propertyName = null) => new(ErrorType.NotFound, code, message, propertyName);
    public static Error Conflict(string code, string message, string? propertyName = null) => new(ErrorType.Conflict, code, message, propertyName);
    public static Error PreconditionFailed(string code, string message, string? propertyName = null) => new(ErrorType.PreconditionFailed, code, message, propertyName);
    public static Error PreconditionRequired(string code, string message, string? propertyName = null) => new(ErrorType.PreconditionRequired, code, message, propertyName);
    public static Error Unauthorized(string code, string message, string? propertyName = null) => new(ErrorType.Unauthorized, code, message, propertyName);
    public static Error Forbidden(string code, string message, string? propertyName = null) => new(ErrorType.Forbidden, code, message, propertyName);
    public static Error Internal(string code, string message, string? propertyName = null) => new(ErrorType.Internal, code, message, propertyName);
}

/// <summary>Outcome of an operation without a value.</summary>
public class Result
{
    protected Result(Error[] errors)
    {
        Errors = errors;
    }

    public bool IsSuccess => Errors.Count == 0;

    public IReadOnlyList<Error> Errors { get; }

    public Error? Error => Errors.FirstOrDefault();

    public static Result Success() => new([]);

    public static Result Failure(Error[] errors) => new(errors);
    public static Result Failure(Error error) => new([error]);


    public static Result WithErrors(IEnumerable<Error> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        return new Result(errors.ToArray());
    }
    // --- Factory to Generic catst ---
    public static TResponse CreateFailure<TResponse>(Error[] errors)
        where TResponse : Result
    {
        // Result mode (no value)
        if (typeof(TResponse) == typeof(Result))
        {
            return (TResponse)Result.Failure(errors);
        }

        // Result<T> state
        if (typeof(TResponse).IsGenericType &&
        typeof(TResponse).GetGenericTypeDefinition() == typeof(Result<>))
        {
            var genericArgument = typeof(TResponse).GetGenericArguments()[0];
            var failureMethod = typeof(Result<>)
                .MakeGenericType(genericArgument)
                .GetMethod(nameof(Result<object>.Failure), [typeof(Error[])])!;

            return (TResponse)failureMethod.Invoke(null, [errors])!;
        }

        throw new InvalidOperationException(
            $"CreateFailure only supports Result and Result<T>. Got: {typeof(TResponse).Name}");
    }
    public static TResponse CreateFailure<TResponse>(Error error)
    where TResponse : Result
    {
        return CreateFailure<TResponse>([error]);
    }
    // --- Implicit conversions ---
    public static implicit operator Result(Error error) => Failure([error]);
    public static implicit operator Result(Error[] errors) => Failure(errors);
}

/// <summary>Outcome of an operation with a value on success.</summary>
public sealed class Result<T> : Result
{
    private readonly T? _value;

    private Result(T value) : base([])
    {
        _value = value;
    }

    private Result(Error[] errors) : base(errors)
    {
    }

    public T Value => IsSuccess
        ? _value!
        : throw new InvalidOperationException("A failed result has no value.");

    public static Result<T> Success(T value) => new(value);

    public static new Result<T> Failure(Error[] errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        return new Result<T>(errors);
    }

    public static Result<T> WithErrors(Error[] errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        return new Result<T>(errors);
    }


    // --- Implicit conversions ---
    public static implicit operator Result<T>(T value) => Success(value);
    public static implicit operator Result<T>(Error error) => Failure([error]);
    public static implicit operator Result<T>(Error[] errors) => Failure(errors);
}
