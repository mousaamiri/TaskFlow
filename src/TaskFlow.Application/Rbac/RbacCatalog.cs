using System.Collections.Frozen;

namespace TaskFlow.Application.Rbac;

/// <summary>Stable canonical permission codes. Never derive these from enum ordinals or client input.</summary>
public static class PermissionCodes
{
    // Administrative (management) capabilities. These can never be obtained from a direct grant.
    public const string RbacRead = "Rbac.Read";
    public const string UsersManage = "Users.Manage";
    public const string RolesAssign = "Roles.Assign";
    public const string RolesAssignPrivileged = "Roles.AssignPrivileged";
    public const string RolePermissionsManage = "RolePermissions.Manage";
    public const string GrantsManage = "Grants.Manage";

    // Business capabilities.
    public const string ProjectsCreate = "Projects.Create";
    public const string ProjectsRead = "Projects.Read";
    public const string ProjectsUpdate = "Projects.Update";
    public const string ProjectsDelete = "Projects.Delete";
    public const string MembersManage = "Members.Manage";
    public const string TasksCreate = "Tasks.Create";
    public const string TasksRead = "Tasks.Read";
    public const string TasksAssign = "Tasks.Assign";
    public const string TasksUpdate = "Tasks.Update";
}

/// <summary>One managed role with its deterministic seed id and privilege classification.</summary>
public sealed record RoleDefinition(Guid Id, string Name, bool IsPrivileged);

/// <summary>One catalogued permission with its deterministic seed id and administrative classification.</summary>
public sealed record PermissionDefinition(Guid Id, string Code, string Description, bool IsAdministrative);

/// <summary>
/// The single source of truth for the six managed roles, the permission catalog and the immutable
/// per-role ceilings. A database mapping may narrow a role but can never widen it beyond its ceiling.
/// </summary>
public static class RbacCatalog
{
    public const string SuperAdmin = "SuperAdmin";
    public const string Admin = "Admin";
    public const string ProjectManager = "ProjectManager";
    public const string TeamLeader = "TeamLeader";
    public const string Employee = "Employee";
    public const string Viewer = "Viewer";

    private static Guid RoleId(int ordinal) => new(ordinal, 0, 0, new byte[8]);

    private static Guid PermissionId(int ordinal) => new(ordinal, 0x0A06, 0, new byte[8]);

    public static IReadOnlyList<RoleDefinition> Roles { get; } =
    [
        new(RoleId(1), SuperAdmin, IsPrivileged: true),
        new(RoleId(2), Admin, IsPrivileged: true),
        new(RoleId(3), ProjectManager, IsPrivileged: false),
        new(RoleId(4), TeamLeader, IsPrivileged: false),
        new(RoleId(5), Employee, IsPrivileged: false),
        new(RoleId(6), Viewer, IsPrivileged: false),
    ];

    public static IReadOnlyList<PermissionDefinition> Permissions { get; } =
    [
        new(PermissionId(1), PermissionCodes.RbacRead, "Read RBAC administration views (roles, permissions, mappings, assignments, grants).", IsAdministrative: true),
        new(PermissionId(2), PermissionCodes.UsersManage, "Manage user accounts.", IsAdministrative: true),
        new(PermissionId(3), PermissionCodes.RolesAssign, "Assign or remove ordinary roles for ordinary users.", IsAdministrative: true),
        new(PermissionId(4), PermissionCodes.RolesAssignPrivileged, "Assign or remove privileged roles (requires step-up).", IsAdministrative: true),
        new(PermissionId(5), PermissionCodes.RolePermissionsManage, "Manage ordinary role permission mappings within the role ceiling.", IsAdministrative: true),
        new(PermissionId(6), PermissionCodes.GrantsManage, "Administer time-limited exceptional grants (requires step-up).", IsAdministrative: true),
        new(PermissionId(7), PermissionCodes.ProjectsCreate, "Create projects.", IsAdministrative: false),
        new(PermissionId(8), PermissionCodes.ProjectsRead, "Read projects.", IsAdministrative: false),
        new(PermissionId(9), PermissionCodes.ProjectsUpdate, "Update projects.", IsAdministrative: false),
        new(PermissionId(10), PermissionCodes.ProjectsDelete, "Delete projects.", IsAdministrative: false),
        new(PermissionId(11), PermissionCodes.MembersManage, "Manage project members.", IsAdministrative: false),
        new(PermissionId(12), PermissionCodes.TasksCreate, "Create tasks.", IsAdministrative: false),
        new(PermissionId(13), PermissionCodes.TasksRead, "Read tasks.", IsAdministrative: false),
        new(PermissionId(14), PermissionCodes.TasksAssign, "Assign tasks.", IsAdministrative: false),
        new(PermissionId(15), PermissionCodes.TasksUpdate, "Update tasks.", IsAdministrative: false),
    ];

    private static readonly FrozenDictionary<string, RoleDefinition> RolesByName =
        Roles.ToFrozenDictionary(role => role.Name, StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenDictionary<string, RoleDefinition> RolesByNormalizedName =
        Roles.ToFrozenDictionary(role => role.Name.ToUpperInvariant(), StringComparer.Ordinal);

    private static readonly FrozenDictionary<Guid, RoleDefinition> RolesById =
        Roles.ToFrozenDictionary(role => role.Id);

    private static readonly FrozenDictionary<string, PermissionDefinition> PermissionsByCode =
        Permissions.ToFrozenDictionary(permission => permission.Code, StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenDictionary<Guid, PermissionDefinition> PermissionsById =
        Permissions.ToFrozenDictionary(permission => permission.Id);

    private static readonly FrozenDictionary<string, FrozenSet<string>> Ceilings =
        new Dictionary<string, FrozenSet<string>>(StringComparer.OrdinalIgnoreCase)
        {
            [SuperAdmin] = Ceiling(
                PermissionCodes.RbacRead,
                PermissionCodes.UsersManage,
                PermissionCodes.RolesAssign,
                PermissionCodes.RolesAssignPrivileged,
                PermissionCodes.RolePermissionsManage,
                PermissionCodes.GrantsManage),
            [Admin] = Ceiling(
                PermissionCodes.RbacRead,
                PermissionCodes.UsersManage,
                PermissionCodes.RolesAssign,
                PermissionCodes.RolePermissionsManage),
            [ProjectManager] = Ceiling(
                PermissionCodes.ProjectsCreate,
                PermissionCodes.ProjectsRead,
                PermissionCodes.ProjectsUpdate,
                PermissionCodes.ProjectsDelete,
                PermissionCodes.MembersManage,
                PermissionCodes.TasksCreate,
                PermissionCodes.TasksRead,
                PermissionCodes.TasksAssign,
                PermissionCodes.TasksUpdate),
            [TeamLeader] = Ceiling(
                PermissionCodes.ProjectsRead,
                PermissionCodes.TasksRead,
                PermissionCodes.TasksCreate,
                PermissionCodes.TasksAssign,
                PermissionCodes.TasksUpdate),
            [Employee] = Ceiling(
                PermissionCodes.ProjectsRead,
                PermissionCodes.TasksRead,
                PermissionCodes.TasksUpdate),
            [Viewer] = Ceiling(
                PermissionCodes.ProjectsRead,
                PermissionCodes.TasksRead),
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private static FrozenSet<string> Ceiling(params string[] codes) =>
        codes.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    public static bool TryGetRole(string? name, out RoleDefinition role)
    {
        if (!string.IsNullOrWhiteSpace(name) && RolesByName.TryGetValue(name.Trim(), out var found))
        {
            role = found;
            return true;
        }

        role = null!;
        return false;
    }

    public static bool TryGetRoleByNormalizedName(string? normalizedName, out RoleDefinition role)
    {
        if (!string.IsNullOrWhiteSpace(normalizedName) && RolesByNormalizedName.TryGetValue(normalizedName, out var found))
        {
            role = found;
            return true;
        }

        role = null!;
        return false;
    }

    public static bool TryGetRoleById(Guid id, out RoleDefinition role) => RolesById.TryGetValue(id, out role!);

    public static bool TryGetPermission(string? code, out PermissionDefinition permission)
    {
        if (!string.IsNullOrWhiteSpace(code) && PermissionsByCode.TryGetValue(code.Trim(), out var found))
        {
            permission = found;
            return true;
        }

        permission = null!;
        return false;
    }

    public static bool TryGetPermissionById(Guid id, out PermissionDefinition permission) =>
        PermissionsById.TryGetValue(id, out permission!);

    public static bool IsPrivilegedRole(string? name) =>
        TryGetRole(name, out var role) && role.IsPrivileged;

    public static bool IsOrdinaryRole(string? name) =>
        TryGetRole(name, out var role) && !role.IsPrivileged;

    public static bool IsAdministrativeCode(string? code) =>
        TryGetPermission(code, out var permission) && permission.IsAdministrative;

    public static bool IsBusinessCode(string? code) =>
        TryGetPermission(code, out var permission) && !permission.IsAdministrative;

    /// <summary>True when <paramref name="code"/> is inside the immutable ceiling of <paramref name="roleName"/>.</summary>
    public static bool IsWithinCeiling(string? roleName, string? code)
    {
        if (!TryGetRole(roleName, out var role) || !TryGetPermission(code, out var permission))
        {
            return false;
        }

        return Ceilings.TryGetValue(role.Name, out var ceiling) && ceiling.Contains(permission.Code);
    }

    public static IReadOnlySet<string> CeilingFor(string? roleName) =>
        TryGetRole(roleName, out var role) && Ceilings.TryGetValue(role.Name, out var ceiling)
            ? ceiling
            : FrozenSet<string>.Empty;

    /// <summary>Returns the canonical catalog code for a raw value, or null when it is unknown.</summary>
    public static string? CanonicalCode(string? code) =>
        TryGetPermission(code, out var permission) ? permission.Code : null;

    /// <summary>Returns the canonical catalog role name for a raw value, or null when it is unknown.</summary>
    public static string? CanonicalRoleName(string? name) =>
        TryGetRole(name, out var role) ? role.Name : null;
}
