using Microsoft.AspNetCore.Authorization;

namespace TaskFlow.API.Authorization;

/// <summary>Requires the authenticated actor to currently hold one canonical global permission.</summary>
public sealed class PermissionRequirement(string permissionCode) : IAuthorizationRequirement
{
    public string PermissionCode { get; } = permissionCode;
}
