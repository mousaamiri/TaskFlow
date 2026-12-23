using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow.API.Tests.Infrastructure;
using TaskFlow.Application.Common;
using TaskFlow.Application.Rbac;
using TaskFlow.Infrastructure.Persistence;

namespace TaskFlow.API.Tests;

[Collection(SqlCollection.Name)]
public sealed class RbacBootstrapTests(TaskFlowApiFactory factory)
{
    private async Task RemoveAllSuperAdminsAsync()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        var roleId = RbacApi.RoleId("SuperAdmin");
        await db.UserRoles.Where(userRole => userRole.RoleId == roleId).ExecuteDeleteAsync();
    }

    private async Task<Result> RunAsync(string? email)
    {
        using var scope = factory.Services.CreateScope();
        var bootstrap = scope.ServiceProvider.GetRequiredService<IRbacBootstrap>();
        return await bootstrap.BootstrapSuperAdminAsync(email, CancellationToken.None);
    }

    [Fact]
    public async Task Bootstrap_assigns_superadmin_once_and_rejects_a_repeat()
    {
        await RemoveAllSuperAdminsAsync();
        var user = await TestUsers.CreateAsync(factory);

        var first = await RunAsync(user.Email);
        Assert.True(first.IsSuccess);

        var second = await RunAsync(user.Email);
        Assert.False(second.IsSuccess);
        Assert.Equal("bootstrap.already_initialized", second.Error!.Code);
    }

    [Fact]
    public async Task Bootstrap_validates_input_and_account_state()
    {
        await RemoveAllSuperAdminsAsync();

        Assert.Equal("bootstrap.email.required", (await RunAsync(" ")).Error!.Code);
        Assert.Equal(
            "bootstrap.user_not_found",
            (await RunAsync($"missing-{Guid.NewGuid():N}@example.com")).Error!.Code);
    }

    [Fact]
    public async Task Concurrent_bootstrap_allows_only_one_winner()
    {
        await RemoveAllSuperAdminsAsync();
        var first = await TestUsers.CreateAsync(factory);
        var second = await TestUsers.CreateAsync(factory);

        var results = await Task.WhenAll(RunAsync(first.Email), RunAsync(second.Email));

        Assert.Equal(1, results.Count(result => result.IsSuccess));
        Assert.Equal(1, results.Count(result => !result.IsSuccess));
    }

    [Fact]
    public async Task Bootstrap_grants_superadmin_and_invalidates_previous_token()
    {
        await RemoveAllSuperAdminsAsync();
        var user = await TestUsers.CreateAsync(factory);
        var initialVersion = await TestUsers.GetAccessVersionAsync(factory, user.Id);
        using var client = await TestUsers.CreateMintedClientAsync(factory, user);
        using (var before = await client.GetAsync("/api/me"))
        {
            Assert.Equal(HttpStatusCode.OK, before.StatusCode);
        }

        var first = await RunAsync(user.Email);
        Assert.True(first.IsSuccess);

        Assert.Equal(initialVersion + 1, await TestUsers.GetAccessVersionAsync(factory, user.Id));
        using (var stale = await client.GetAsync("/api/me"))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, stale.StatusCode);
        }

        var repeat = await RunAsync(user.Email);
        Assert.False(repeat.IsSuccess);
        Assert.Equal("bootstrap.already_initialized", repeat.Error!.Code);
        Assert.Equal(initialVersion + 1, await TestUsers.GetAccessVersionAsync(factory, user.Id));
    }
}
