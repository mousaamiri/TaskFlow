using TaskFlow.Application.Rbac;

namespace TaskFlow.API.Contracts;

public sealed record RoleResponse(Guid Id, string Name, bool IsPrivileged)
{
    internal static RoleResponse From(RoleDto role) => new(role.Id, role.Name, role.IsPrivileged);
}

public sealed record PermissionResponse(string Code, string Description, bool IsAdministrative)
{
    internal static PermissionResponse From(PermissionDto permission) =>
        new(permission.Code, permission.Description, permission.IsAdministrative);
}

public sealed record RolePermissionsResponse(Guid RoleId, string RoleName, IReadOnlyList<string> Permissions)
{
    internal static RolePermissionsResponse From(RolePermissionsDto dto) =>
        new(dto.RoleId, dto.RoleName, dto.Permissions);
}

public sealed record UserRolesResponse(Guid UserId, IReadOnlyList<RoleResponse> Roles)
{
    internal static UserRolesResponse From(UserRolesDto dto) =>
        new(dto.UserId, dto.Roles.Select(RoleResponse.From).ToArray());
}

public sealed record UserPermissionsResponse(Guid UserId, IReadOnlyList<string> Permissions)
{
    internal static UserPermissionsResponse From(UserPermissionsDto dto) =>
        new(dto.UserId, dto.Permissions);
}

public sealed record GrantResponse(
    Guid Id,
    Guid UserId,
    string PermissionCode,
    Guid GrantedBy,
    string Reason,
    DateTimeOffset GrantedAtUtc,
    DateTimeOffset ExpiresAtUtc,
    DateTimeOffset? RevokedAtUtc,
    Guid? RevokedBy)
{
    internal static GrantResponse From(GrantDto grant) => new(
        grant.Id,
        grant.UserId,
        grant.PermissionCode,
        grant.GrantedBy,
        grant.Reason,
        grant.GrantedAtUtc,
        grant.ExpiresAtUtc,
        grant.RevokedAtUtc,
        grant.RevokedBy);
}

public sealed record UserGrantsResponse(Guid UserId, IReadOnlyList<GrantResponse> Grants)
{
    internal static UserGrantsResponse From(UserGrantsDto dto) =>
        new(dto.UserId, dto.Grants.Select(GrantResponse.From).ToArray());
}

public sealed record CreateGrantRequest(string? PermissionCode, string? Reason, DateTimeOffset? ExpiresAtUtc);
