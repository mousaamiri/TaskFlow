using TaskFlow.Application.Rbac;

namespace TaskFlow.Application.Tests.Rbac;

public class RbacCatalogTests
{
    [Fact]
    public void Roles_are_exactly_the_six_managed_roles()
    {
        var names = RbacCatalog.Roles.Select(role => role.Name).ToArray();

        Assert.Equal(
            ["SuperAdmin", "Admin", "ProjectManager", "TeamLeader", "Employee", "Viewer"],
            names);
        Assert.Equal(6, RbacCatalog.Roles.Select(role => role.Id).Distinct().Count());
        Assert.All(RbacCatalog.Roles, role => Assert.NotEqual(Guid.Empty, role.Id));
    }

    [Fact]
    public void Privileged_roles_are_superadmin_and_admin_only()
    {
        var privileged = RbacCatalog.Roles
            .Where(role => role.IsPrivileged)
            .Select(role => role.Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(["Admin", "SuperAdmin"], privileged);
        Assert.True(RbacCatalog.IsPrivilegedRole("SuperAdmin"));
        Assert.True(RbacCatalog.IsPrivilegedRole("admin"));
        Assert.False(RbacCatalog.IsPrivilegedRole("ProjectManager"));
        Assert.False(RbacCatalog.IsPrivilegedRole("Unknown"));
        Assert.True(RbacCatalog.IsOrdinaryRole("Viewer"));
        Assert.False(RbacCatalog.IsOrdinaryRole("SuperAdmin"));
    }

    [Fact]
    public void Permission_catalog_has_stable_unique_codes_and_ids()
    {
        var codes = RbacCatalog.Permissions.Select(permission => permission.Code).ToArray();

        Assert.Equal(15, codes.Length);
        Assert.Equal(15, codes.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(15, RbacCatalog.Permissions.Select(permission => permission.Id).Distinct().Count());
        Assert.All(RbacCatalog.Permissions, permission => Assert.NotEqual(Guid.Empty, permission.Id));
        Assert.Contains(PermissionCodes.ProjectsCreate, codes);
        Assert.Contains(PermissionCodes.GrantsManage, codes);
    }

    [Fact]
    public void Administrative_and_business_codes_are_classified()
    {
        Assert.True(RbacCatalog.IsAdministrativeCode(PermissionCodes.RbacRead));
        Assert.True(RbacCatalog.IsAdministrativeCode(PermissionCodes.GrantsManage));
        Assert.False(RbacCatalog.IsAdministrativeCode(PermissionCodes.ProjectsCreate));
        Assert.True(RbacCatalog.IsBusinessCode(PermissionCodes.TasksUpdate));
        Assert.False(RbacCatalog.IsBusinessCode(PermissionCodes.RolesAssign));
        Assert.False(RbacCatalog.IsBusinessCode("Made.Up"));
    }

    [Theory]
    [InlineData("SuperAdmin", new[]
    {
        "Rbac.Read", "Users.Manage", "Roles.Assign", "Roles.AssignPrivileged",
        "RolePermissions.Manage", "Grants.Manage",
    })]
    [InlineData("Admin", new[]
    {
        "Rbac.Read", "Users.Manage", "Roles.Assign", "RolePermissions.Manage",
    })]
    [InlineData("ProjectManager", new[]
    {
        "Projects.Create", "Projects.Read", "Projects.Update", "Projects.Delete",
        "Members.Manage", "Tasks.Create", "Tasks.Read", "Tasks.Assign", "Tasks.Update",
    })]
    [InlineData("TeamLeader", new[]
    {
        "Projects.Read", "Tasks.Read", "Tasks.Create", "Tasks.Assign", "Tasks.Update",
    })]
    [InlineData("Employee", new[]
    {
        "Projects.Read", "Tasks.Read", "Tasks.Update",
    })]
    [InlineData("Viewer", new[]
    {
        "Projects.Read", "Tasks.Read",
    })]
    public void Ceiling_matches_the_expected_matrix(string roleName, string[] expected)
    {
        var actual = RbacCatalog.CeilingFor(roleName).OrderBy(code => code, StringComparer.Ordinal).ToArray();

        Assert.Equal(expected.OrderBy(code => code, StringComparer.Ordinal).ToArray(), actual);
    }

    [Fact]
    public void Admin_and_superadmin_have_no_business_capabilities()
    {
        foreach (var role in new[] { "Admin", "SuperAdmin" })
        {
            foreach (var code in RbacCatalog.CeilingFor(role))
            {
                Assert.True(RbacCatalog.IsAdministrativeCode(code), $"{role} should not hold business code {code}.");
            }
        }
    }

    [Fact]
    public void Viewer_ceiling_is_read_only()
    {
        Assert.All(RbacCatalog.CeilingFor("Viewer"), code => Assert.EndsWith(".Read", code, StringComparison.Ordinal));
        Assert.False(RbacCatalog.IsWithinCeiling("Viewer", PermissionCodes.ProjectsCreate));
        Assert.False(RbacCatalog.IsWithinCeiling("Viewer", PermissionCodes.TasksUpdate));
        Assert.True(RbacCatalog.IsWithinCeiling("Viewer", PermissionCodes.ProjectsRead));
    }

    [Fact]
    public void IsWithinCeiling_is_false_for_unknown_role_or_code()
    {
        Assert.False(RbacCatalog.IsWithinCeiling("Ghost", PermissionCodes.ProjectsRead));
        Assert.False(RbacCatalog.IsWithinCeiling("Viewer", "Ghost.Code"));
        Assert.False(RbacCatalog.IsWithinCeiling(null, PermissionCodes.ProjectsRead));
    }

    [Fact]
    public void Lookups_are_case_insensitive_and_trimmed()
    {
        Assert.True(RbacCatalog.TryGetPermission("  projects.create  ", out var permission));
        Assert.Equal(PermissionCodes.ProjectsCreate, permission.Code);
        Assert.Equal(PermissionCodes.ProjectsCreate, RbacCatalog.CanonicalCode("PROJECTS.CREATE"));
        Assert.True(RbacCatalog.TryGetRole("viewer", out var role));
        Assert.Equal("Viewer", role.Name);
        Assert.Equal("Viewer", RbacCatalog.CanonicalRoleName(" VIEWER "));
        Assert.Null(RbacCatalog.CanonicalCode("nope"));
        Assert.Null(RbacCatalog.CanonicalRoleName("nope"));
    }

    [Fact]
    public void Empty_ceiling_is_returned_for_unknown_role()
    {
        Assert.Empty(RbacCatalog.CeilingFor("Ghost"));
    }
}
