using Microsoft.EntityFrameworkCore;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Rbac;

namespace TaskFlow.Infrastructure.Persistence;

internal sealed class AccessStateReader(TaskFlowDbContext db) : IAccessStateReader
{
    private static readonly string[] PrivilegedRoleNames =
    [
        RbacCatalog.SuperAdmin.ToUpperInvariant(),
        RbacCatalog.Admin.ToUpperInvariant(),
    ];

    public async Task<UserAccessState?> GetAsync(Guid userId, CancellationToken cancellationToken) =>
        await db.Users.AsNoTracking()
            .Where(user => user.Id == userId)
            .Select(user => new UserAccessState(
                user.Id,
                user.AccessVersion,
                user.IsActive,
                user.EmailConfirmed,
                db.UserRoles.Any(userRole => userRole.UserId == user.Id
                    && db.Roles.Any(role => role.Id == userRole.RoleId
                        && role.NormalizedName != null
                        && PrivilegedRoleNames.Contains(role.NormalizedName)))))
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<UserSessionAccessState?> GetWithSessionAsync(
        Guid userId,
        Guid sessionId,
        CancellationToken cancellationToken) =>
        await (
            from session in db.RefreshSessions.AsNoTracking()
            join user in db.Users.AsNoTracking() on session.UserId equals user.Id
            where session.Id == sessionId && session.UserId == userId
            select new UserSessionAccessState(
                user.Id,
                user.AccessVersion,
                user.IsActive,
                user.EmailConfirmed,
                session.Id,
                session.UserId,
                session.AccessVersionAtLogin,
                session.RevokedAtUtc != null,
                session.ExpiresAtUtc,
                session.TwoFactorVerifiedAtLogin,
                db.UserRoles.Any(userRole => userRole.UserId == user.Id
                    && db.Roles.Any(role => role.Id == userRole.RoleId
                        && role.NormalizedName != null
                        && PrivilegedRoleNames.Contains(role.NormalizedName))))
        ).SingleOrDefaultAsync(cancellationToken);
}
