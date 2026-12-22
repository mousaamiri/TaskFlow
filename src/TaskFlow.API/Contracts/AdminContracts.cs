namespace TaskFlow.API.Contracts;

public sealed record RoleResponse(Guid Id, string Name, bool IsPrivileged);

public sealed record PermissionResponse(string Code, string Description, bool IsAdministrative);

public sealed record RolePermissionsResponse(Guid RoleId, string RoleName, IReadOnlyList<string> Permissions);

public sealed record UserRolesResponse(Guid UserId, IReadOnlyList<RoleResponse> Roles);

public sealed record UserPermissionsResponse(Guid UserId, IReadOnlyList<string> Permissions);

public sealed record GrantResponse(
    Guid Id,
    Guid UserId,
    string PermissionCode,
    Guid GrantedBy,
    string Reason,
    DateTimeOffset GrantedAtUtc,
    DateTimeOffset ExpiresAtUtc,
    DateTimeOffset? RevokedAtUtc,
    Guid? RevokedBy);

public sealed record UserGrantsResponse(Guid UserId, IReadOnlyList<GrantResponse> Grants);

public sealed record CreateGrantRequest(string? PermissionCode, string? Reason, DateTimeOffset? ExpiresAtUtc);
