using TaskFlow.Application.Common;

namespace TaskFlow.Application.Rbac;

public sealed record RoleInfo(Guid Id, string Name, bool IsPrivileged);

public sealed record PermissionInfo(Guid Id, string Code, string Description, bool IsAdministrative);

public sealed record UserAccountInfo(Guid Id, bool IsActive, bool IsEmailConfirmed);

public sealed record GrantInfo(
    Guid Id,
    Guid UserId,
    string PermissionCode,
    Guid GrantedBy,
    string Reason,
    DateTimeOffset GrantedAtUtc,
    DateTimeOffset ExpiresAtUtc,
    DateTimeOffset? RevokedAtUtc,
    Guid? RevokedBy);

/// <summary>
/// Narrow persistence/Identity abstraction used by the RBAC administration use cases. Infrastructure owns
/// the EF queries, Identity <c>UserManager</c> calls, transactions and concurrency protection.
/// </summary>
public interface IRbacStore
{
    Task<IReadOnlyList<RoleInfo>> ListRolesAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<PermissionInfo>> ListPermissionsAsync(CancellationToken cancellationToken);

    Task<RoleInfo?> FindRoleByIdAsync(Guid roleId, CancellationToken cancellationToken);

    Task<IReadOnlyList<string>> GetRolePermissionCodesAsync(Guid roleId, CancellationToken cancellationToken);

    Task<IReadOnlyList<RoleInfo>> GetUserRolesAsync(Guid userId, CancellationToken cancellationToken);

    Task<UserAccountInfo?> FindUserAsync(Guid userId, CancellationToken cancellationToken);

    Task<IReadOnlyList<GrantInfo>> ListGrantsAsync(Guid userId, CancellationToken cancellationToken);

    Task<GrantInfo?> FindGrantAsync(Guid userId, Guid grantId, CancellationToken cancellationToken);

    Task<Result> AddRolePermissionAsync(Guid roleId, Guid permissionId, CancellationToken cancellationToken);

    Task<Result> RemoveRolePermissionAsync(Guid roleId, Guid permissionId, CancellationToken cancellationToken);

    Task<Result> AssignRoleAsync(Guid userId, Guid roleId, CancellationToken cancellationToken);

    Task<Result> RemoveRoleAsync(Guid userId, Guid roleId, CancellationToken cancellationToken);

    Task<Result<GrantInfo>> CreateGrantAsync(
        Guid userId,
        Guid permissionId,
        string reason,
        DateTimeOffset expiresAtUtc,
        Guid grantedBy,
        CancellationToken cancellationToken);

    Task<Result> RevokeGrantAsync(Guid userId, Guid grantId, Guid revokedBy, CancellationToken cancellationToken);
}
