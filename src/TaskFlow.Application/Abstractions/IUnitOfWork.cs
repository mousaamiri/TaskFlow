namespace TaskFlow.Application.Abstractions;

public interface IUnitOfWork
{
    /// <exception cref="ConcurrencyConflictException">The row was changed or removed by someone else.</exception>
    Task SaveChangesAsync(CancellationToken cancellationToken);
}
