using MediatR;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Common;

namespace TaskFlow.Application.Behaviors;

/// <summary>
/// Persists a write use case once its handler reported success and maps an optimistic concurrency conflict
/// to a failed result. Read use cases and failed results are returned untouched, so a query never writes and
/// no handler calls SaveChanges.
/// </summary>
public sealed class UnitOfWorkBehavior<TRequest, TResponse>(IUnitOfWork unitOfWork)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
    where TResponse : Result
{
    /// <summary>
    /// The write use cases are exactly the requests that implement <see cref="ICommand"/> or
    /// <see cref="ICommand{TResponse}"/>, so a command that is not named <c>…Command</c> is still
    /// persisted and a query is never saved by mistake. The contract list is read once per request type.
    /// </summary>
    private static readonly bool IsWriteRequest = typeof(TRequest)
        .GetInterfaces()
        .Any(static contract =>
            contract == typeof(ICommand)
            || (contract.IsGenericType && contract.GetGenericTypeDefinition() == typeof(ICommand<>)));

    /// <summary>
    /// The single concurrency failure shared by every write use case, so no Command has to declare one.
    /// A new aggregate that needs its own code should introduce its own mapping instead of reusing this one.
    /// </summary>
    private static readonly Error ConcurrencyConflict =
        Error.PreconditionFailed("project.version_mismatch", "The project was modified by another request.");

    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken cancellationToken)
    {
        var response = await next(cancellationToken);

        if (!IsWriteRequest || !response.IsSuccess)
        {
            return response;
        }

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (ConcurrencyConflictException)
        {
            // The stored row changed after the handler read it, so the whole write is rejected and the
            // tracked changes are never committed.
            return Result.CreateFailure<TResponse>([ConcurrencyConflict]);
        }

        return response;
    }
}
