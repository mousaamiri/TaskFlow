using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow.API.Tests.Infrastructure;
using TaskFlow.Application.Common;
using TaskFlow.Application.Rbac;
using TaskFlow.Infrastructure.Persistence;

namespace TaskFlow.API.Tests;

[Collection(SqlCollection.Name)]
public sealed class RbacStoreConcurrencyTests(TaskFlowApiFactory factory)
{
    private async Task RemoveAllSuperAdminsAsync()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        var roleId = RbacApi.RoleId("SuperAdmin");
        await db.UserRoles.Where(userRole => userRole.RoleId == roleId).ExecuteDeleteAsync();
    }

    private async Task<Result> RemoveSuperAdminAsync(Guid userId)
    {
        using var scope = factory.Services.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<IRbacStore>();
        return await store.RemoveRoleAsync(userId, RbacApi.RoleId("SuperAdmin"), CancellationToken.None);
    }

    [Fact]
    public async Task Removing_the_last_eligible_superadmin_is_blocked()
    {
        await RemoveAllSuperAdminsAsync();
        var only = await TestUsers.CreateAsync(factory, "SuperAdmin");

        var result = await RemoveSuperAdminAsync(only.Id);

        Assert.False(result.IsSuccess);
        Assert.Equal("rbac.last_superadmin", result.Error!.Code);
    }

    [Fact]
    public async Task Concurrent_superadmin_removals_leave_at_least_one_eligible_superadmin()
    {
        await RemoveAllSuperAdminsAsync();
        var first = await TestUsers.CreateAsync(factory, "SuperAdmin");
        var second = await TestUsers.CreateAsync(factory, "SuperAdmin");

        var results = await Task.WhenAll(
            RemoveSuperAdminAsync(first.Id),
            RemoveSuperAdminAsync(second.Id));

        Assert.Equal(1, results.Count(result => result.IsSuccess));
        Assert.Equal(1, results.Count(result => !result.IsSuccess));
        Assert.Equal("rbac.last_superadmin", results.Single(result => !result.IsSuccess).Error!.Code);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        var remaining = await db.UserRoles.CountAsync(userRole => userRole.RoleId == RbacApi.RoleId("SuperAdmin"));
        Assert.Equal(1, remaining);
    }
}
