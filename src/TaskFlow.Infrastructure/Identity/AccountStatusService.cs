using Microsoft.EntityFrameworkCore;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Common;
using TaskFlow.Application.Rbac;
using TaskFlow.Infrastructure.Persistence;
using TaskFlow.Infrastructure.Rbac;

namespace TaskFlow.Infrastructure.Identity;

internal sealed class AccountStatusService(
    TaskFlowDbContext db,
    ISessionService sessions,
    IDatabaseLock databaseLock) : IAccountStatusService
{
    private const string SuperAdminLock = "TaskFlow:SuperAdmin";

    public async Task<Result> SetActiveAsync(Guid userId, bool isActive, CancellationToken cancellationToken)
    {
        if (!isActive)
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            await RbacSqlLocks.AcquireAsync(db, SuperAdminLock, cancellationToken);
            await databaseLock.AcquireAsync(SessionLocks.User(userId), cancellationToken);
            if (await IsEligibleSuperAdminAsync(userId, cancellationToken)
                && await CountEligibleSuperAdminsAsync(cancellationToken) <= 1)
            {
                return Error.Conflict(
                    "rbac.last_superadmin",
                    "The last eligible SuperAdmin cannot be deactivated.");
            }

            var deactivated = await UpdateStatusAsync(userId, isActive: false, cancellationToken);
            if (!deactivated.IsSuccess)
            {
                return deactivated;
            }

            // Deactivation is a security event: every existing session family must be revoked in the same
            // transaction so re-activation can never revive an old session.
            await sessions.RevokeAllForUserAsync(userId, "deactivated", cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Result.Success();
        }

        return await UpdateStatusAsync(userId, isActive: true, cancellationToken);
    }

    private async Task<Result> UpdateStatusAsync(Guid userId, bool isActive, CancellationToken cancellationToken)
    {
        var affected = await db.Users
            .Where(user => user.Id == userId && user.IsActive != isActive)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(user => user.IsActive, isActive)
                    .SetProperty(user => user.AccessVersion, user => user.AccessVersion + 1)
                    .SetProperty(user => user.ConcurrencyStamp, Guid.NewGuid().ToString()),
                cancellationToken);

        if (affected == 1)
        {
            return Result.Success();
        }

        var exists = await db.Users.AsNoTracking()
            .AnyAsync(user => user.Id == userId, cancellationToken);
        return exists
            ? Result.Success()
            : Error.NotFound("user.not_found", "User was not found.");
    }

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
