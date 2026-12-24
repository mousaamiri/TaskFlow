using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using TaskFlow.Domain.Audit;

namespace TaskFlow.Infrastructure.Persistence;

/// <summary>
/// Rejects any attempt to update or delete an <see cref="AuditLog"/> through the change tracker. Inserts are
/// allowed. The database trigger created by the phase 10 migration enforces the same rule server-side.
/// </summary>
public sealed class AuditLogSaveChangesInterceptor : SaveChangesInterceptor
{
    private const string AppendOnlyMessage = "AuditLogs is append-only.";

    public override InterceptionResult<int> SavingChanges(
        DbContextEventData eventData,
        InterceptionResult<int> result)
    {
        ThrowIfAuditLogMutated(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        ThrowIfAuditLogMutated(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private static void ThrowIfAuditLogMutated(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        var mutated = context.ChangeTracker.Entries<AuditLog>()
            .Any(entry => entry.State is EntityState.Modified or EntityState.Deleted);
        if (mutated)
        {
            throw new InvalidOperationException(AppendOnlyMessage);
        }
    }
}
