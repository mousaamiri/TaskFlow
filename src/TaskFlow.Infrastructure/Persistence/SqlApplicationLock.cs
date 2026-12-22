using TaskFlow.Application.Abstractions;

namespace TaskFlow.Infrastructure.Persistence;

internal sealed class SqlApplicationLock(TaskFlowDbContext db) : IDatabaseLock
{
    public Task AcquireAsync(string resource, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException(
                "A transaction must be started before acquiring an application lock.");
        }

        return SqlApplicationLocks.AcquireAsync(db, resource, cancellationToken);
    }
}
