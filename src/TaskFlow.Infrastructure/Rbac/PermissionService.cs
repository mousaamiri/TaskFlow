using Microsoft.EntityFrameworkCore;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Common;
using TaskFlow.Application.Rbac;
using TaskFlow.Infrastructure.Persistence;

namespace TaskFlow.Infrastructure.Rbac;

/// <summary>
/// Resolves effective global capabilities from live database state. The acting identity always comes from
/// the validated principal (<see cref="ICurrentUser"/>); token roles and persisted claims are never trusted.
/// </summary>
internal sealed class PermissionService(
    TaskFlowDbContext db,
    ICurrentUser currentUser,
    TimeProvider timeProvider) : IPermissionService
{
    public async Task<PermissionDecision> EvaluateCurrentActorAsync(
        string permissionCode,
        CancellationToken cancellationToken)
    {
        if (!currentUser.IsAuthenticated || currentUser.UserId is not { } actorId)
        {
            return PermissionDecision.Denied(Error.Unauthorized("auth.unauthorized", "Authentication is required."));
        }

        if (!RbacCatalog.TryGetPermission(permissionCode, out var permission))
        {
            return PermissionDecision.Denied(Error.Forbidden("permission.unknown", "Unknown permission."));
        }

        if (!await IsActorEligibleAsync(actorId, cancellationToken))
        {
            return PermissionDecision.Denied(Denied);
        }

        var effective = await ResolveEffectivePermissionsAsync(
            actorId,
            timeProvider.GetUtcNow(),
            cancellationToken);

        return effective.Contains(permission.Code)
            ? PermissionDecision.Allowed()
            : PermissionDecision.Denied(Denied);
    }

    public async Task<IReadOnlyList<string>> GetCurrentActorPermissionsAsync(CancellationToken cancellationToken)
    {
        if (!currentUser.IsAuthenticated || currentUser.UserId is not { } actorId)
        {
            return [];
        }

        var effective = await ResolveEffectivePermissionsAsync(
            actorId,
            timeProvider.GetUtcNow(),
            cancellationToken);

        return effective.OrderBy(code => code, StringComparer.Ordinal).ToArray();
    }

    public async Task<Result<IReadOnlyList<string>>> GetPermissionsForTargetAsync(
        Guid targetUserId,
        CancellationToken cancellationToken)
    {
        var decision = await EvaluateCurrentActorAsync(PermissionCodes.RbacRead, cancellationToken);
        if (!decision.IsAllowed)
        {
            return decision.Error!;
        }

        var effective = await ResolveEffectivePermissionsAsync(
            targetUserId,
            timeProvider.GetUtcNow(),
            cancellationToken);

        IReadOnlyList<string> result = effective.OrderBy(code => code, StringComparer.Ordinal).ToArray();
        return Result<IReadOnlyList<string>>.Success(result);
    }

    private static Error Denied =>
        Error.Forbidden("permission.denied", "You do not have permission to perform this action.");

    private async Task<bool> IsActorEligibleAsync(Guid actorId, CancellationToken cancellationToken)
    {
        var user = await db.Users.AsNoTracking()
            .Where(candidate => candidate.Id == actorId)
            .Select(candidate => new { candidate.IsActive, candidate.EmailConfirmed })
            .SingleOrDefaultAsync(cancellationToken);

        return user is { IsActive: true, EmailConfirmed: true };
    }

    private async Task<HashSet<string>> ResolveEffectivePermissionsAsync(
        Guid userId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);

        var roles = await (
            from userRole in db.UserRoles
            join role in db.Roles on userRole.RoleId equals role.Id
            where userRole.UserId == userId
            select new { role.Id, role.NormalizedName }
        ).AsNoTracking().ToListAsync(cancellationToken);

        var managedRoles = new Dictionary<Guid, string>();
        foreach (var role in roles)
        {
            if (RbacCatalog.TryGetRoleByNormalizedName(role.NormalizedName, out var definition))
            {
                managedRoles[role.Id] = definition.Name;
            }
        }

        if (managedRoles.Count > 0)
        {
            var roleIds = managedRoles.Keys.ToArray();
            var mapped = await (
                from rolePermission in db.RolePermissions
                join permission in db.Permissions on rolePermission.PermissionId equals permission.Id
                where roleIds.Contains(rolePermission.RoleId)
                select new { rolePermission.RoleId, permission.Code }
            ).AsNoTracking().ToListAsync(cancellationToken);

            foreach (var item in mapped)
            {
                if (managedRoles.TryGetValue(item.RoleId, out var roleName)
                    && RbacCatalog.TryGetPermission(item.Code, out var permission)
                    && RbacCatalog.IsWithinCeiling(roleName, permission.Code))
                {
                    result.Add(permission.Code);
                }
            }
        }

        var grantCodes = await (
            from grant in db.UserPermissions
            join permission in db.Permissions on grant.PermissionId equals permission.Id
            where grant.UserId == userId
                && grant.RevokedAtUtc == null
                && grant.GrantedAtUtc <= now
                && now < grant.ExpiresAtUtc
            select permission.Code
        ).AsNoTracking().ToListAsync(cancellationToken);

        foreach (var code in grantCodes)
        {
            if (RbacCatalog.TryGetPermission(code, out var permission) && !permission.IsAdministrative)
            {
                result.Add(permission.Code);
            }
        }

        return result;
    }
}
