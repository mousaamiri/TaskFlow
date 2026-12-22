using TaskFlow.Application.Rbac;

namespace TaskFlow.Application.Tests.Rbac;

public class RbacRulesTests
{
    [Fact]
    public void SuperAdmin_can_manage_any_target()
    {
        Assert.True(RbacRules.CanManageTarget(["SuperAdmin"], ["SuperAdmin"]));
        Assert.True(RbacRules.CanManageTarget(["SuperAdmin"], ["Admin"]));
        Assert.True(RbacRules.CanManageTarget(["SuperAdmin"], ["Viewer"]));
        Assert.True(RbacRules.CanManageTarget(["SuperAdmin"], []));
    }

    [Fact]
    public void Non_superadmin_can_manage_only_ordinary_targets()
    {
        Assert.True(RbacRules.CanManageTarget(["Admin"], ["Viewer"]));
        Assert.True(RbacRules.CanManageTarget(["Admin"], []));
        Assert.False(RbacRules.CanManageTarget(["Admin"], ["Admin"]));
        Assert.False(RbacRules.CanManageTarget(["Admin"], ["SuperAdmin"]));
        Assert.False(RbacRules.CanManageTarget(["ProjectManager"], ["Admin"]));
        Assert.True(RbacRules.CanManageTarget(["ProjectManager"], ["Employee"]));
    }

    [Fact]
    public void CanEditRoleMapping_rejects_privileged_roles()
    {
        Assert.False(RbacRules.CanEditRoleMapping(["SuperAdmin"], "SuperAdmin"));
        Assert.False(RbacRules.CanEditRoleMapping(["SuperAdmin"], "Admin"));
        Assert.False(RbacRules.CanEditRoleMapping(["Admin"], "Admin"));
    }

    [Fact]
    public void CanEditRoleMapping_rejects_roles_the_actor_holds()
    {
        Assert.False(RbacRules.CanEditRoleMapping(["Admin"], "Admin"));
        Assert.False(RbacRules.CanEditRoleMapping(["TeamLeader"], "TeamLeader"));
        Assert.True(RbacRules.CanEditRoleMapping(["Admin"], "Viewer"));
        Assert.True(RbacRules.CanEditRoleMapping(["SuperAdmin"], "Viewer"));
    }

    [Fact]
    public void CanEditRoleMapping_rejects_unknown_role()
    {
        Assert.False(RbacRules.CanEditRoleMapping(["Admin"], "Ghost"));
    }

    [Fact]
    public void IsDelegableGrantCode_allows_only_business_codes()
    {
        Assert.True(RbacRules.IsDelegableGrantCode(PermissionCodes.ProjectsCreate));
        Assert.True(RbacRules.IsDelegableGrantCode(PermissionCodes.TasksUpdate));
        Assert.False(RbacRules.IsDelegableGrantCode(PermissionCodes.RolesAssign));
        Assert.False(RbacRules.IsDelegableGrantCode(PermissionCodes.GrantsManage));
        Assert.False(RbacRules.IsDelegableGrantCode("Made.Up"));
        Assert.False(RbacRules.IsDelegableGrantCode(null));
    }
}
