using TaskFlow.Application.Auth;

namespace TaskFlow.Application.Tests.Auth;

public sealed class TwoFactorPolicyTests
{
    [Theory]
    [InlineData("SuperAdmin")]
    [InlineData("Admin")]
    [InlineData("superadmin")]
    [InlineData("ADMIN")]
    public void Privileged_roles_are_mandatory(string role)
    {
        Assert.True(TwoFactorPolicy.IsMandatory([role]));
    }

    [Theory]
    [InlineData("ProjectManager")]
    [InlineData("TeamLeader")]
    [InlineData("Employee")]
    [InlineData("Viewer")]
    [InlineData("projectmanager")]
    public void Ordinary_roles_are_optional(string role)
    {
        Assert.False(TwoFactorPolicy.IsMandatory([role]));
    }

    [Fact]
    public void Empty_role_set_is_optional()
    {
        Assert.False(TwoFactorPolicy.IsMandatory([]));
    }

    [Fact]
    public void Any_privileged_role_makes_the_set_mandatory()
    {
        Assert.True(TwoFactorPolicy.IsMandatory(["Employee", "Admin"]));
        Assert.True(TwoFactorPolicy.IsMandatory(["Viewer", "SuperAdmin"]));
        Assert.False(TwoFactorPolicy.IsMandatory(["Employee", "Viewer"]));
    }
}
