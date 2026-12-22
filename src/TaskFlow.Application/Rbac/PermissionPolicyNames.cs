namespace TaskFlow.Application.Rbac;

/// <summary>
/// The reserved policy-name space for dynamic permission policies: <c>Permission:&lt;canonical-code&gt;</c>.
/// Parsing is exact: unknown, empty, malformed or non-canonical names in the reserved space are rejected
/// (fail closed) and never fall back to a permissive policy.
/// </summary>
public static class PermissionPolicyNames
{
    public const string Prefix = "Permission:";

    public const string ProjectsCreate = Prefix + PermissionCodes.ProjectsCreate;
    public const string ProjectsRead = Prefix + PermissionCodes.ProjectsRead;
    public const string ProjectsUpdate = Prefix + PermissionCodes.ProjectsUpdate;
    public const string ProjectsDelete = Prefix + PermissionCodes.ProjectsDelete;
    public const string MembersManage = Prefix + PermissionCodes.MembersManage;
    public const string TasksCreate = Prefix + PermissionCodes.TasksCreate;
    public const string TasksRead = Prefix + PermissionCodes.TasksRead;
    public const string TasksAssign = Prefix + PermissionCodes.TasksAssign;
    public const string TasksUpdate = Prefix + PermissionCodes.TasksUpdate;

    public static string For(string permissionCode) => Prefix + permissionCode;

    public static bool IsReserved(string? policyName) =>
        policyName is not null && policyName.StartsWith(Prefix, StringComparison.Ordinal);

    public static bool TryParse(string? policyName, out PermissionDefinition permission)
    {
        permission = null!;
        if (!IsReserved(policyName))
        {
            return false;
        }

        var code = policyName![Prefix.Length..];
        if (string.IsNullOrEmpty(code) || !RbacCatalog.TryGetPermission(code, out var found))
        {
            return false;
        }

        // Only the exact canonical spelling is accepted; case variants and whitespace are malformed.
        if (!string.Equals(code, found.Code, StringComparison.Ordinal))
        {
            return false;
        }

        permission = found;
        return true;
    }
}
