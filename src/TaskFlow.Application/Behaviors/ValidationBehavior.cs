using FluentValidation;
using FluentValidation.Results;
using MediatR;
using TaskFlow.Application.Common;

namespace TaskFlow.Application.Behaviors;

/// <summary>
/// Runs the FluentValidation validators registered for a request before its handler. The first failure
/// short-circuits the pipeline with a failed result, so an invalid request never reaches the handler and
/// never touches the database. Requests without a validator continue straight to the handler.
/// </summary>
public sealed class ValidationBehavior<TRequest, TResponse>(IEnumerable<IValidator<TRequest>> validators)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
    where TResponse : Result
{
    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken cancellationToken)
    {
        if (!validators.Any())
        {
            return await next(cancellationToken);
        }

        var context = new ValidationContext<TRequest>(request);
        ValidationResult[] results = await Task.WhenAll(
            validators.Select(validator => validator.ValidateAsync(context, cancellationToken)));

        var failures = results
            .Where(result => !result.IsValid)
            .SelectMany(result => result.Errors)
            .ToList();

        if (failures.Count == 0)
        {
            return await next(cancellationToken);
        }

        // A validator may attach the typed Error (for example a 428 precondition) through WithState;
        // otherwise the failure is a request-shape error and keeps its stable code when one is declared.
        var errors = failures.Select(failure =>
            failure.CustomState as Error ?? Error.Validation(ResolveErrorCode(failure), failure.ErrorMessage, failure.PropertyName))
            .ToArray();

        return Result.CreateFailure<TResponse>(errors);
    }

    /// <summary>
    /// FluentValidation defaults an undeclared ErrorCode to the property validator name (for example
    /// <c>NotEmptyValidator</c>). Those are implementation details, so they fall back to the published
    /// <c>{RequestName}.{PropertyName}</c> convention; explicitly declared codes are preserved.
    /// </summary>
    private static string ResolveErrorCode(ValidationFailure failure) =>
        string.IsNullOrWhiteSpace(failure.ErrorCode) || failure.ErrorCode.EndsWith("Validator", StringComparison.Ordinal)
            ? $"{typeof(TRequest).Name}.{failure.PropertyName}"
            : failure.ErrorCode;

}
