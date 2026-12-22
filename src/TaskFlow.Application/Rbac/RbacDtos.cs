namespace TaskFlow.Application.Rbac;

public sealed record RoleDto(Guid Id, string Name, bool IsPrivileged);

public sealed record PermissionDto(string Code, string Description, bool IsAdministrative);

public sealed record RolePermissionsDto(Guid RoleId, string RoleName, IReadOnlyList<string> Permissions);

public sealed record UserRolesDto(Guid UserId, IReadOnlyList<RoleDto> Roles);

public sealed record UserPermissionsDto(Guid UserId, IReadOnlyList<string> Permissions);

public sealed record GrantDto(
    Guid Id,
    Guid UserId,
    string PermissionCode,
    Guid GrantedBy,
    string Reason,
    DateTimeOffset GrantedAtUtc,
    DateTimeOffset ExpiresAtUtc,
    DateTimeOffset? RevokedAtUtc,
    Guid? RevokedBy);

public sealed record UserGrantsDto(Guid UserId, IReadOnlyList<GrantDto> Grants);
