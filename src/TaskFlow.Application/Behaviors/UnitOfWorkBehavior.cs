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
    /// Fallback concurrency failure for write use cases that do not declare their own code.
    /// </summary>
    private static readonly Error DefaultConcurrencyConflict = ConcurrencyErrors.Project;

    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken cancellationToken)
    {
        if (!IsWriteRequest)
        {
            return await next(cancellationToken);
        }

        TResponse response;
        try
        {
            response = await next(cancellationToken);
        }
        catch
        {
            await RollbackIfActiveAsync();
            throw;
        }

        if (!response.IsSuccess)
        {
            await RollbackIfActiveAsync();
            return response;
        }

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
            if (unitOfWork.HasActiveTransaction)
            {
                await unitOfWork.CommitTransactionAsync(cancellationToken);
            }
        }
        catch (ConcurrencyConflictException)
        {
            // The stored row changed after the handler read it, so the whole write is rejected and the
            // tracked changes are never committed.
            await RollbackIfActiveAsync();
            return Result.CreateFailure<TResponse>([ConcurrencyErrorFor(request)]);
        }
        catch
        {
            await RollbackIfActiveAsync();
            throw;
        }

        return response;
    }

    private static Error ConcurrencyErrorFor(TRequest request) =>
        request is IConcurrencyErrorSource source ? source.ConcurrencyError : DefaultConcurrencyConflict;

    private async Task RollbackIfActiveAsync()
    {
        if (unitOfWork.HasActiveTransaction)
        {
            await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
        }
    }
}
