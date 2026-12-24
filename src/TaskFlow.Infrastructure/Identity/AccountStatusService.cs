using Microsoft.EntityFrameworkCore;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Audit;
using TaskFlow.Application.Common;
using TaskFlow.Application.Rbac;
using TaskFlow.Infrastructure.Persistence;
using TaskFlow.Infrastructure.Rbac;

namespace TaskFlow.Infrastructure.Identity;

internal sealed class AccountStatusService(
    TaskFlowDbContext db,
    ISessionService sessions,
    IDatabaseLock databaseLock,
    IAuditLogWriter audit,
    TimeProvider timeProvider) : IAccountStatusService
{
    private const string SuperAdminLock = "TaskFlow:SuperAdmin";

    /// <summary>
    /// Changes an account's active flag atomically with its access version, security stamp, sessions and
    /// challenges. The operation is idempotent: a repeated call that does not change the status returns
    /// success without writing a second audit record.
    /// </summary>
    public Task<Result> SetActiveAsync(
        Guid userId,
        bool isActive,
        CancellationToken cancellationToken,
        Guid? actorId = null) =>
        isActive
            ? ReactivateAsync(userId, actorId, cancellationToken)
            : DeactivateAsync(userId, actorId, cancellationToken);

    private async Task<Result> DeactivateAsync(Guid userId, Guid? actorId, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await RbacSqlLocks.AcquireAsync(db, SuperAdminLock, cancellationToken);
        await databaseLock.AcquireAsync(SessionLocks.User(userId), cancellationToken);
        if (await IsEligibleSuperAdminAsync(userId, cancellationToken)
            && await CountEligibleSuperAdminsAsync(cancellationToken) <= 1)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            await audit.TryWriteIndependentAsync(
                new AuditEvent(
                    actorId, AuditActions.SensitiveDenial, AuditResourceTypes.User, userId.ToString(), AuditOutcomes.Denied),
                CancellationToken.None);
            return Error.Conflict(
                "rbac.last_superadmin",
                "The last eligible SuperAdmin cannot be deactivated.");
        }

        var now = timeProvider.GetUtcNow();
        var affected = await db.Users
            .Where(user => user.Id == userId && user.IsActive)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(user => user.IsActive, false)
                    .SetProperty(user => user.AccessVersion, user => user.AccessVersion + 1)
                    .SetProperty(user => user.SecurityStamp, Guid.NewGuid().ToString())
                    .SetProperty(user => user.ConcurrencyStamp, Guid.NewGuid().ToString()),
                cancellationToken);

        if (affected == 0
            && !await db.Users.AsNoTracking().AnyAsync(user => user.Id == userId, cancellationToken))
        {
            await transaction.RollbackAsync(cancellationToken);
            return Error.NotFound("user.not_found", "User was not found.");
        }

        // Deactivation is a security event: every existing session family and open challenge must be
        // invalidated in the same transaction so re-activation can never revive an old session.
        await sessions.RevokeAllForUserAsync(userId, "deactivated", cancellationToken);
        await InvalidateOpenChallengesAsync(userId, now, cancellationToken);

        // Only an actual status change produces an audit record; an idempotent repeat is a silent success.
        if (affected == 1)
        {
            audit.Add(new AuditEvent(
                actorId,
                AuditActions.AccountDeactivated,
                AuditResourceTypes.User,
                userId.ToString(),
                AuditOutcomes.Success));
            await db.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return Result.Success();
    }

    private async Task<Result> ReactivateAsync(Guid userId, Guid? actorId, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await databaseLock.AcquireAsync(SessionLocks.User(userId), cancellationToken);

        var now = timeProvider.GetUtcNow();
        var affected = await db.Users
            .Where(user => user.Id == userId && !user.IsActive)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(user => user.IsActive, true)
                    .SetProperty(user => user.AccessVersion, user => user.AccessVersion + 1)
                    .SetProperty(user => user.SecurityStamp, Guid.NewGuid().ToString())
                    .SetProperty(user => user.ConcurrencyStamp, Guid.NewGuid().ToString()),
                cancellationToken);

        if (affected == 0)
        {
            var exists = await db.Users.AsNoTracking()
                .AnyAsync(user => user.Id == userId, cancellationToken);
            await transaction.RollbackAsync(cancellationToken);
            return exists
                ? Result.Success()
                : Error.NotFound("user.not_found", "User was not found.");
        }

        // Re-activation never revives an old session or challenge: every open challenge is consumed and any
        // lingering session family is revoked in the same transaction.
        await InvalidateOpenChallengesAsync(userId, now, cancellationToken);
        await sessions.RevokeAllForUserAsync(userId, "reactivated", cancellationToken);

        audit.Add(new AuditEvent(
            actorId,
            AuditActions.AccountReactivated,
            AuditResourceTypes.User,
            userId.ToString(),
            AuditOutcomes.Success));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success();
    }

    private Task InvalidateOpenChallengesAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken) =>
        db.TwoFactorChallenges
            .Where(challenge => challenge.UserId == userId && challenge.ConsumedAtUtc == null)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(challenge => challenge.ConsumedAtUtc, now)
                    .SetProperty(challenge => challenge.ConcurrencyStamp, Guid.NewGuid()),
                cancellationToken);

    private async Task<bool> IsEligibleSuperAdminAsync(Guid userId, CancellationToken cancellationToken)
    {
        var normalized = RbacCatalog.SuperAdmin.ToUpperInvariant();
        return await (
            from userRole in db.UserRoles
            join role in db.Roles on userRole.RoleId equals role.Id
            join user in db.Users on userRole.UserId equals user.Id
            where userRole.UserId == userId
                && role.NormalizedName == normalized
                && user.IsActive
                && user.EmailConfirmed
            select userRole.UserId
        ).AnyAsync(cancellationToken);
    }

    private async Task<int> CountEligibleSuperAdminsAsync(CancellationToken cancellationToken)
    {
        var normalized = RbacCatalog.SuperAdmin.ToUpperInvariant();
        return await (
            from userRole in db.UserRoles
            join role in db.Roles on userRole.RoleId equals role.Id
            join user in db.Users on userRole.UserId equals user.Id
            where role.NormalizedName == normalized && user.IsActive && user.EmailConfirmed
            select userRole.UserId
        ).Distinct().CountAsync(cancellationToken);
    }
}
