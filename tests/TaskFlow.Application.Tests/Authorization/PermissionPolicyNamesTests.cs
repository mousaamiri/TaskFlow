using TaskFlow.Application.Rbac;

namespace TaskFlow.Application.Tests.Authorization;

public class PermissionPolicyNamesTests
{
    [Theory]
    [InlineData("Permission:Tasks.Update", "Tasks.Update")]
    [InlineData("Permission:Projects.Create", "Projects.Create")]
    [InlineData("Permission:Members.Manage", "Members.Manage")]
    public void TryParse_accepts_the_exact_canonical_policy_name(string policyName, string expectedCode)
    {
        Assert.True(PermissionPolicyNames.IsReserved(policyName));
        Assert.True(PermissionPolicyNames.TryParse(policyName, out var permission));
        Assert.Equal(expectedCode, permission.Code);
    }

    [Theory]
    [InlineData("Permission:")]
    [InlineData("Permission:Unknown.Code")]
    [InlineData("Permission:tasks.update")]
    [InlineData("Permission:Tasks.update")]
    [InlineData("Permission: Tasks.Update")]
    [InlineData("Permission:Tasks.Update ")]
    [InlineData("Permission:Tasks.Update:Extra")]
    [InlineData("Permission:Tasks.Delete")]
    public void TryParse_rejects_unknown_empty_malformed_or_non_canonical_names_in_the_reserved_space(
        string policyName)
    {
        Assert.True(PermissionPolicyNames.IsReserved(policyName));
        Assert.False(PermissionPolicyNames.TryParse(policyName, out _));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Tasks.Update")]
    [InlineData("Default")]
    [InlineData("Fallback")]
    public void IsReserved_is_false_for_names_outside_the_reserved_prefix(string? policyName)
    {
        Assert.False(PermissionPolicyNames.IsReserved(policyName));
        Assert.False(PermissionPolicyNames.TryParse(policyName, out _));
    }

    [Fact]
    public void For_builds_the_reserved_policy_name()
    {
        Assert.Equal("Permission:Tasks.Read", PermissionPolicyNames.For(PermissionCodes.TasksRead));
    }
}
