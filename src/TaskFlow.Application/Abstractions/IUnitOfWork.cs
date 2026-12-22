namespace TaskFlow.Application.Abstractions;

public interface IUnitOfWork
{
    /// <summary>True when <see cref="BeginTransactionAsync"/> started a transaction that is still open.</summary>
    bool HasActiveTransaction { get; }

    /// <exception cref="ConcurrencyConflictException">The row was changed or removed by someone else.</exception>
    Task SaveChangesAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Starts an explicit transaction for a write use case that must hold database locks until commit.
    /// The unit-of-work behavior remains the only owner of SaveChanges and commit.
    /// </summary>
    Task BeginTransactionAsync(CancellationToken cancellationToken);

    /// <summary>Commits the transaction started by <see cref="BeginTransactionAsync"/>, if any.</summary>
    Task CommitTransactionAsync(CancellationToken cancellationToken);

    /// <summary>Rolls back the transaction started by <see cref="BeginTransactionAsync"/>, if any.</summary>
    Task RollbackTransactionAsync(CancellationToken cancellationToken);
}
