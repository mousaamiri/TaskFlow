using MediatR;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Common;

namespace TaskFlow.Application.Behaviors;

/// <summary>
/// Runs the validators registered for a request before its handler. The first error short-circuits the
/// pipeline with a failed result, so an invalid request never reaches the handler and never touches the
/// database. Requests without a validator continue straight to the handler.
/// </summary>
public sealed class ValidationBehavior<TRequest, TResponse>(IEnumerable<IValidator<TRequest>> validators)
    : IPipelineBehavior<TRequest, TResponse>
   where TRequest : IRequest<TResponse>
    where TResponse : Result
{
    public Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken cancellationToken)
    {
        foreach (var validator in validators)
        {
            var errors = validator.Validate(request);
            if (errors.Count > 0)
            {
                // The request contract is broken, so the handler never runs and the database is untouched.
                return Task.FromResult(Result.Failed<TResponse>(errors[0]));
            }
        }

        return next(cancellationToken);
    }
}
