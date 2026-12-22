using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using TaskFlow.Application.Common;
using TaskFlow.Application.Rbac;
using TaskFlow.Domain.Common;
using TaskFlow.Domain.Rbac;
using TaskFlow.Infrastructure.Identity;
using TaskFlow.Infrastructure.Persistence;

namespace TaskFlow.Infrastructure.Rbac;

internal sealed class RbacStore(
    TaskFlowDbContext db,
    UserManager<ApplicationUser> users,
    TimeProvider timeProvider) : IRbacStore
{
    public async Task<IReadOnlyList<RoleInfo>> ListRolesAsync(CancellationToken cancellationToken)
    {
        var normalizedNames = RbacCatalog.Roles.Select(role => role.Name.ToUpperInvariant()).ToArray();
        var roles = await db.Roles.AsNoTracking()
            .Where(role => role.NormalizedName != null && normalizedNames.Contains(role.NormalizedName))
            .Select(role => new { role.Id, role.NormalizedName })
            .ToListAsync(cancellationToken);

        return roles
            .Select(role => RbacCatalog.TryGetRoleByNormalizedName(role.NormalizedName, out var definition)
                ? new RoleInfo(role.Id, definition.Name, definition.IsPrivileged)
                : null)
            .Where(role => role is not null)
            .Select(role => role!)
            .OrderBy(role => role.Name, StringComparer.Ordinal)
            .ToArray();
    }

    public async Task<IReadOnlyList<PermissionInfo>> ListPermissionsAsync(CancellationToken cancellationToken)
    {
        var permissions = await db.Permissions.AsNoTracking()
            .Select(permission => new { permission.Id, permission.Code })
            .ToListAsync(cancellationToken);

        return permissions
            .Select(permission => RbacCatalog.TryGetPermission(permission.Code, out var definition)
                ? new PermissionInfo(permission.Id, definition.Code, definition.Description, definition.IsAdministrative)
                : null)
            .Where(permission => permission is not null)
            .Select(permission => permission!)
            .OrderBy(permission => permission.Code, StringComparer.Ordinal)
            .ToArray();
    }

    public async Task<RoleInfo?> FindRoleByIdAsync(Guid roleId, CancellationToken cancellationToken)
    {
        var role = await db.Roles.AsNoTracking()
            .Where(candidate => candidate.Id == roleId)
            .Select(candidate => new { candidate.Id, candidate.NormalizedName })
            .SingleOrDefaultAsync(cancellationToken);

        return role is not null && RbacCatalog.TryGetRoleByNormalizedName(role.NormalizedName, out var definition)
            ? new RoleInfo(role.Id, definition.Name, definition.IsPrivileged)
            : null;
    }

    public async Task<IReadOnlyList<string>> GetRolePermissionCodesAsync(Guid roleId, CancellationToken cancellationToken) =>
        await (
            from rolePermission in db.RolePermissions
            join permission in db.Permissions on rolePermission.PermissionId equals permission.Id
            where rolePermission.RoleId == roleId
            select permission.Code
        ).AsNoTracking().ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<RoleInfo>> GetUserRolesAsync(Guid userId, CancellationToken cancellationToken)
    {
        var roles = await (
            from userRole in db.UserRoles
            join role in db.Roles on userRole.RoleId equals role.Id
            where userRole.UserId == userId
            select new { role.Id, role.NormalizedName }
        ).AsNoTracking().ToListAsync(cancellationToken);

        return roles
            .Select(role => RbacCatalog.TryGetRoleByNormalizedName(role.NormalizedName, out var definition)
                ? new RoleInfo(role.Id, definition.Name, definition.IsPrivileged)
                : null)
            .Where(role => role is not null)
            .Select(role => role!)
            .ToArray();
    }

    public async Task<UserAccountInfo?> FindUserAsync(Guid userId, CancellationToken cancellationToken) =>
        await db.Users.AsNoTracking()
            .Where(user => user.Id == userId)
            .Select(user => new UserAccountInfo(user.Id, user.IsActive, user.EmailConfirmed))
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<GrantInfo>> ListGrantsAsync(Guid userId, CancellationToken cancellationToken) =>
        await (
            from grant in db.UserPermissions
            join permission in db.Permissions on grant.PermissionId equals permission.Id
            where grant.UserId == userId
            select new GrantInfo(
                grant.Id,
                grant.UserId,
                permission.Code,
                grant.GrantedBy,
                grant.Reason,
                grant.GrantedAtUtc,
                grant.ExpiresAtUtc,
                grant.RevokedAtUtc,
                grant.RevokedBy)
        ).AsNoTracking().ToListAsync(cancellationToken);

    public async Task<GrantInfo?> FindGrantAsync(Guid userId, Guid grantId, CancellationToken cancellationToken) =>
        await (
            from grant in db.UserPermissions
            join permission in db.Permissions on grant.PermissionId equals permission.Id
            where grant.Id == grantId && grant.UserId == userId
            select new GrantInfo(
                grant.Id,
                grant.UserId,
                permission.Code,
                grant.GrantedBy,
                grant.Reason,
                grant.GrantedAtUtc,
                grant.ExpiresAtUtc,
                grant.RevokedAtUtc,
                grant.RevokedBy)
        ).AsNoTracking().SingleOrDefaultAsync(cancellationToken);

    public async Task<Result> AddRolePermissionAsync(
        Guid roleId,
        Guid permissionId,
        CancellationToken cancellationToken)
    {
        var exists = await db.RolePermissions
            .AnyAsync(
                mapping => mapping.RoleId == roleId && mapping.PermissionId == permissionId,
                cancellationToken);
        if (exists)
        {
            return Error.Conflict("role_permission.already_exists", "The role already has this permission.");
        }

        db.RolePermissions.Add(new RolePermission(roleId, permissionId));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            db.ChangeTracker.Clear();
            return Error.Conflict("role_permission.already_exists", "The role already has this permission.");
        }

        return Result.Success();
    }

    public async Task<Result> RemoveRolePermissionAsync(
        Guid roleId,
        Guid permissionId,
        CancellationToken cancellationToken)
    {
        var mapping = await db.RolePermissions
            .SingleOrDefaultAsync(
                candidate => candidate.RoleId == roleId && candidate.PermissionId == permissionId,
                cancellationToken);
        if (mapping is null)
        {
            return Error.NotFound("role_permission.not_found", "The role does not have this permission.");
        }

        db.RolePermissions.Remove(mapping);
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result> AssignRoleAsync(Guid userId, Guid roleId, CancellationToken cancellationToken)
    {
        var role = await db.Roles.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == roleId, cancellationToken);
        if (role is null)
        {
            return Error.NotFound("role.not_found", "Role was not found.");
        }

        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return Error.NotFound("user.not_found", "User was not found.");
        }

        try
        {
            var result = await users.AddToRoleAsync(user, role.Name!);
            if (!result.Succeeded)
            {
                return Error.Conflict("role.assign_failed", "The role could not be assigned.");
            }
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            db.ChangeTracker.Clear();
            return Error.Conflict("role.already_assigned", "The user already has this role.");
        }

        return Result.Success();
    }

    public async Task<Result> RemoveRoleAsync(Guid userId, Guid roleId, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var role = await db.Roles.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == roleId, cancellationToken);
        if (role is null)
        {
            return Error.NotFound("role.not_found", "Role was not found.");
        }

        var isSuperAdminRole = string.Equals(
            role.NormalizedName,
            RbacCatalog.SuperAdmin.ToUpperInvariant(),
            StringComparison.Ordinal);
        if (isSuperAdminRole)
        {
            await RbacSqlLocks.AcquireAsync(db, "TaskFlow:SuperAdmin", cancellationToken);
            if (await IsEligibleSuperAdminAsync(userId, cancellationToken)
                && await CountEligibleSuperAdminsAsync(cancellationToken) <= 1)
            {
                return Error.Conflict(
                    "rbac.last_superadmin",
                    "The last eligible SuperAdmin cannot be demoted.");
            }
        }

        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return Error.NotFound("user.not_found", "User was not found.");
        }

        var result = await users.RemoveFromRoleAsync(user, role.Name!);
        if (!result.Succeeded)
        {
            return Error.Conflict("role.remove_failed", "The role could not be removed.");
        }

        await transaction.CommitAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result<GrantInfo>> CreateGrantAsync(
        Guid userId,
        Guid permissionId,
        string reason,
        DateTimeOffset expiresAtUtc,
        Guid grantedBy,
        CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await RbacSqlLocks.AcquireAsync(
            db,
            $"TaskFlow:Grant:{userId:N}:{permissionId:N}",
            cancellationToken);

        var existing = await db.UserPermissions
            .SingleOrDefaultAsync(
                grant => grant.UserId == userId
                    && grant.PermissionId == permissionId
                    && grant.RevokedAtUtc == null,
                cancellationToken);

        if (existing is not null)
        {
            if (existing.ExpiresAtUtc > now)
            {
                return Error.Conflict(
                    "grant.duplicate_active",
                    "An active grant already exists for this user and permission.");
            }

            // Flush the close first so the filtered unique index slot is free before inserting the replacement.
            existing.CloseExpired(now, grantedBy);
            await db.SaveChangesAsync(cancellationToken);
        }

        var permissionCode = await db.Permissions.AsNoTracking()
            .Where(permission => permission.Id == permissionId)
            .Select(permission => permission.Code)
            .SingleAsync(cancellationToken);

        UserPermission grant;
        try
        {
            grant = UserPermission.Create(
                Guid.CreateVersion7(),
                userId,
                permissionId,
                grantedBy,
                reason,
                now,
                expiresAtUtc);
        }
        catch (DomainException exception)
        {
            return Error.Validation(exception.Code, exception.Message);
        }

        db.UserPermissions.Add(grant);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            db.ChangeTracker.Clear();
            return Error.Conflict(
                "grant.duplicate_active",
                "An active grant already exists for this user and permission.");
        }

        await transaction.CommitAsync(cancellationToken);

        return new GrantInfo(
            grant.Id,
            grant.UserId,
            permissionCode,
            grant.GrantedBy,
            grant.Reason,
            grant.GrantedAtUtc,
            grant.ExpiresAtUtc,
            grant.RevokedAtUtc,
            grant.RevokedBy);
    }

    public async Task<Result> RevokeGrantAsync(
        Guid userId,
        Guid grantId,
        Guid revokedBy,
        CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var existing = await db.UserPermissions.AsNoTracking()
            .Where(grant => grant.Id == grantId && grant.UserId == userId)
            .Select(grant => new { grant.Id, grant.RevokedAtUtc })
            .SingleOrDefaultAsync(cancellationToken);

        if (existing is null)
        {
            return Error.NotFound("grant.not_found", "Grant was not found.");
        }

        if (existing.RevokedAtUtc is not null)
        {
            return Error.Conflict("grant.already_revoked", "The grant is already revoked.");
        }

        var affected = await db.UserPermissions
            .Where(grant => grant.Id == grantId && grant.UserId == userId && grant.RevokedAtUtc == null)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(grant => grant.RevokedAtUtc, now)
                    .SetProperty(grant => grant.RevokedBy, revokedBy),
                cancellationToken);

        return affected == 0
            ? Error.Conflict("grant.already_revoked", "The grant is already revoked.")
            : Result.Success();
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

    private static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: 2601 or 2627 };
}
