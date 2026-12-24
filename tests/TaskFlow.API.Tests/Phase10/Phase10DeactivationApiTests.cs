using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.JsonWebTokens;
using TaskFlow.API.Tests.Infrastructure;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Audit;
using TaskFlow.Application.Common;
using TaskFlow.Application.Rbac;
using TaskFlow.Domain.Sessions;
using TaskFlow.Infrastructure.Identity;
using TaskFlow.Infrastructure.Persistence;

namespace TaskFlow.API.Tests.Phase10;

/// <summary>
/// The brief's headline negative criterion: after a deactivation commits, a previously valid access token,
/// refresh token, session and pending challenge can no longer reach a protected resource, and a new login is
/// refused. Everything runs over the real HTTPS pipeline with real cookies, CSRF and SQL Server persistence.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class Phase10DeactivationApiTests(TaskFlowApiFactory factory)
{
    [Fact]
    public async Task Deactivation_commits_then_revokes_access_refresh_session_and_new_login()
    {
        var target = await TestUsers.CreateAsync(factory);
        using var targetClient = Phase10Api.NewClient(factory);
        var login = await AuthTestDriver.LoginAsync(targetClient, target);
        var sessionId = SidOf(login.AccessToken);

        var actor = await TestUsers.CreateAsync(factory, RbacCatalog.Admin);
        using var actorClient = await TestUsers.CreateClientForUserAsync(factory, actor);

        using (var pre = await Phase10Api.GetWithBearerAsync(factory, "/api/me", login.AccessToken))
        {
            Assert.Equal(HttpStatusCode.OK, pre.StatusCode);
        }

        using (var response = await actorClient.PostAsync($"/api/admin/users/{target.Id}/deactivate", null))
        {
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        }

        using (var after = await Phase10Api.GetWithBearerAsync(factory, "/api/me", login.AccessToken))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, after.StatusCode);
        }

        var (refreshStatus, _, _) = await AuthTestDriver.SendRefreshAsync(
            factory, login.RefreshToken, login.CsrfCookie, login.CsrfToken);
        Assert.Equal(HttpStatusCode.Unauthorized, refreshStatus);

        Assert.Equal(HttpStatusCode.Unauthorized, await AttemptLoginAsync(factory, target.Email!));

        Assert.NotNull((await ReadSessionAsync(sessionId))!.RevokedAtUtc);
        Assert.False(await IsActiveAsync(target.Id));

        var audit = await Phase10Api.AuditForAsync(factory, target.Id.ToString());
        Assert.Contains(
            audit,
            row => row.Action == AuditActions.AccountDeactivated && row.Outcome == AuditOutcomes.Success);
    }

    [Fact]
    public async Task Admin_actor_cannot_deactivate_a_privileged_target()
    {
        var actor = await TestUsers.CreateAsync(factory, RbacCatalog.Admin);
        using var actorClient = await TestUsers.CreateClientForUserAsync(factory, actor);
        var target = await TestUsers.CreateAsync(factory, RbacCatalog.SuperAdmin);

        using (var response = await actorClient.PostAsync($"/api/admin/users/{target.Id}/deactivate", null))
        {
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        Assert.True(await IsActiveAsync(target.Id));
    }

    [Fact]
    public async Task Actor_cannot_change_their_own_account_status()
    {
        var actor = await TestUsers.CreateAsync(factory, RbacCatalog.Admin);
        using var actorClient = await TestUsers.CreateClientForUserAsync(factory, actor);

        using (var response = await actorClient.PostAsync($"/api/admin/users/{actor.Id}/deactivate", null))
        {
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        Assert.True(await IsActiveAsync(actor.Id));
    }

    [Fact]
    public async Task Concurrent_deactivation_cannot_remove_the_last_superadmin()
    {
        var baseConnection = factory.Services.GetRequiredService<IConfiguration>()
            .GetConnectionString("TaskFlowTests")!;
        var builder = new SqlConnectionStringBuilder(baseConnection);
        var database = $"TaskFlow_Tests_LastAdmin_{Guid.NewGuid():N}";
        var connectionString = new SqlConnectionStringBuilder(baseConnection) { InitialCatalog = database }.ConnectionString;

        try
        {
            await CreateDatabaseAsync(builder, database);
            await using (var db = CreateContext(connectionString))
            {
                await db.Database.MigrateAsync();
            }

            using var host = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            {
                services.RemoveAll(typeof(DbContextOptions<TaskFlowDbContext>));
                services.RemoveAll(typeof(IDbContextOptionsConfiguration<TaskFlowDbContext>));
                services.AddDbContext<TaskFlowDbContext>(options => options.UseSqlServer(connectionString));
            }));

            var ids = new List<Guid>();
            using (var scope = host.Services.CreateScope())
            {
                var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
                for (var index = 0; index < 2; index++)
                {
                    var id = Guid.NewGuid();
                    var email = $"{id:N}@example.com";
                    var user = new ApplicationUser
                    {
                        Id = id,
                        Email = email,
                        UserName = email,
                        EmailConfirmed = true,
                        IsActive = true,
                    };
                    var created = await users.CreateAsync(user, TestUsers.Password);
                    Assert.True(created.Succeeded, string.Join(", ", created.Errors.Select(error => error.Description)));
                    var assigned = await users.AddToRoleAsync(user, RbacCatalog.SuperAdmin);
                    Assert.True(assigned.Succeeded, string.Join(", ", assigned.Errors.Select(error => error.Description)));
                    ids.Add(id);
                }
            }

            var results = await Task.WhenAll(
                DeactivateAsync(host, ids[0]),
                DeactivateAsync(host, ids[1]));

            Assert.Single(results, result => result.IsSuccess);
            var conflict = results.Single(result => !result.IsSuccess);
            Assert.Equal("rbac.last_superadmin", conflict.Error!.Code);

            using (var scope = host.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
                var active = await db.Users
                    .Where(user => ids.Contains(user.Id) && user.IsActive)
                    .CountAsync();
                Assert.Equal(1, active);
            }
        }
        finally
        {
            await DropDatabaseAsync(builder, database);
        }
    }

    /// <summary>
    /// The last-SuperAdmin guard exercised through the real HTTP pipeline instead of the status service. It runs
    /// on an isolated database holding exactly two SuperAdmins, because the shared test database contains
    /// additional seeded administrators that would keep the "last" condition unreachable. Both actors sign in for
    /// real with TOTP and then deactivate one another concurrently, so the loser must be refused with the stable
    /// 409 <c>rbac.last_superadmin</c> problem.
    /// </summary>
    [Fact]
    public async Task Concurrent_superadmin_deactivation_over_http_keeps_one_administrator()
    {
        var baseConnection = factory.Services.GetRequiredService<IConfiguration>()
            .GetConnectionString("TaskFlowTests")!;
        var builder = new SqlConnectionStringBuilder(baseConnection);
        var database = $"TaskFlow_Tests_LastAdminHttp_{Guid.NewGuid():N}";
        var connectionString = new SqlConnectionStringBuilder(baseConnection) { InitialCatalog = database }.ConnectionString;

        try
        {
            await CreateDatabaseAsync(builder, database);
            await using (var db = CreateContext(connectionString))
            {
                await db.Database.MigrateAsync();
            }

            using var host = factory.WithWebHostBuilder(configuration => configuration.ConfigureServices(services =>
            {
                services.RemoveAll(typeof(DbContextOptions<TaskFlowDbContext>));
                services.RemoveAll(typeof(IDbContextOptionsConfiguration<TaskFlowDbContext>));
                services.AddDbContext<TaskFlowDbContext>(options => options.UseSqlServer(connectionString));
            }));

            var seeded = await SeedSuperAdminsAsync(host, count: 2);
            var firstToken = await SignInOverHttpAsync(host, seeded[0].Email);
            var secondToken = await SignInOverHttpAsync(host, seeded[1].Email);

            var gate = new Phase10Api.ReleaseGate(2);
            var results = await Task.WhenAll(
                DeactivateOverHttpAsync(host, gate, firstToken, seeded[1].Id),
                DeactivateOverHttpAsync(host, gate, secondToken, seeded[0].Id));

            Assert.Equal(1, results.Count(result => result.Status == HttpStatusCode.NoContent));
            var rejected = Assert.Single(results, result => result.Status != HttpStatusCode.NoContent);
            Assert.Equal(HttpStatusCode.Conflict, rejected.Status);
            Assert.Equal("rbac.last_superadmin", rejected.Code);

            var active = await Phase10Api.QueryAsync(host, db => db.Users.AsNoTracking()
                .CountAsync(user => (user.Id == seeded[0].Id || user.Id == seeded[1].Id) && user.IsActive));
            Assert.Equal(1, active);

            var rejectedIndex = Array.FindIndex(results, result => result.Status != HttpStatusCode.NoContent);
            var refusedTargetId = rejectedIndex == 0 ? seeded[1].Id : seeded[0].Id;
            var denialAudit = await Phase10Api.AuditForAsync(host, refusedTargetId.ToString());
            Assert.Contains(
                denialAudit,
                row => row.Action == AuditActions.SensitiveDenial && row.Outcome == AuditOutcomes.Denied);
        }
        finally
        {
            await DropDatabaseAsync(builder, database);
        }
    }

    private static async Task<(Guid Id, string Email)[]> SeedSuperAdminsAsync(
        WebApplicationFactory<Program> host,
        int count)
    {
        var seeded = new List<(Guid Id, string Email)>();
        using var scope = host.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        for (var index = 0; index < count; index++)
        {
            var id = Guid.NewGuid();
            var email = $"{id:N}@example.com";
            var user = new ApplicationUser
            {
                Id = id,
                Email = email,
                UserName = email,
                EmailConfirmed = true,
                IsActive = true,
            };
            var created = await users.CreateAsync(user, TestUsers.Password);
            Assert.True(created.Succeeded, string.Join(", ", created.Errors.Select(error => error.Description)));
            var assigned = await users.AddToRoleAsync(user, RbacCatalog.SuperAdmin);
            Assert.True(assigned.Succeeded, string.Join(", ", assigned.Errors.Select(error => error.Description)));
            var reset = await users.ResetAuthenticatorKeyAsync(user);
            Assert.True(reset.Succeeded, string.Join(", ", reset.Errors.Select(error => error.Description)));
            var enabled = await users.SetTwoFactorEnabledAsync(user, true);
            Assert.True(enabled.Succeeded, string.Join(", ", enabled.Errors.Select(error => error.Description)));
            seeded.Add((id, email));
        }

        return [.. seeded];
    }

    private static async Task<string> SignInOverHttpAsync(WebApplicationFactory<Program> host, string email)
    {
        string? key;
        using (var scope = host.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            key = await users.GetAuthenticatorKeyAsync((await users.FindByEmailAsync(email))!);
        }

        Assert.False(string.IsNullOrWhiteSpace(key));
        using var client = Phase10Api.NewClient(host);
        return await Phase10Api.LoginWithTotpAsync(client, email, TestUsers.Password, key!);
    }

    private static async Task<(HttpStatusCode Status, string? Code)> DeactivateOverHttpAsync(
        WebApplicationFactory<Program> host,
        Phase10Api.ReleaseGate gate,
        string accessToken,
        Guid targetId)
    {
        using var client = Phase10Api.NewClient(host, handleCookies: false);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        await gate.WaitAsync();
        using var response = await client.PostAsync($"/api/admin/users/{targetId}/deactivate", null);
        return (response.StatusCode, await Phase10Api.ProblemCodeAsync(response));
    }

    private static async Task<Result> DeactivateAsync(
        WebApplicationFactory<Program> host,
        Guid userId)
    {
        using var scope = host.Services.CreateScope();
        var status = scope.ServiceProvider.GetRequiredService<IAccountStatusService>();
        return await status.SetActiveAsync(userId, false, CancellationToken.None);
    }

    private static async Task<HttpStatusCode> AttemptLoginAsync(
        WebApplicationFactory<Program> host,
        string email)
    {
        using var client = Phase10Api.NewClient(host);
        var (csrfToken, _) = await Phase10Api.CsrfAsync(client);
        using var response = await Phase10Api.PostJsonAsync(
            client,
            "/api/auth/login",
            new { email, password = TestUsers.Password },
            csrfToken);
        return response.StatusCode;
    }

    private async Task<bool> IsActiveAsync(Guid userId) =>
        await Phase10Api.QueryAsync(factory, db => db.Users.AsNoTracking()
            .Where(user => user.Id == userId)
            .Select(user => user.IsActive)
            .SingleAsync());

    private async Task<RefreshSession?> ReadSessionAsync(Guid sessionId) =>
        await Phase10Api.QueryAsync(factory, db => db.RefreshSessions.AsNoTracking()
            .SingleOrDefaultAsync(session => session.Id == sessionId));

    private static Guid SidOf(string accessToken) =>
        Guid.Parse(new JsonWebTokenHandler().ReadJsonWebToken(accessToken).GetClaim("sid").Value);

    private static TaskFlowDbContext CreateContext(string connectionString) =>
        new(new DbContextOptionsBuilder<TaskFlowDbContext>().UseSqlServer(connectionString).Options);

    private static async Task CreateDatabaseAsync(SqlConnectionStringBuilder template, string database)
    {
        var master = new SqlConnectionStringBuilder(template.ConnectionString) { InitialCatalog = "master" };
        await using var connection = new SqlConnection(master.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"CREATE DATABASE [{database}];";
        await command.ExecuteNonQueryAsync();
    }

    private static async Task DropDatabaseAsync(SqlConnectionStringBuilder template, string database)
    {
        var master = new SqlConnectionStringBuilder(template.ConnectionString) { InitialCatalog = "master" };
        await using var connection = new SqlConnection(master.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText =
            $"IF DB_ID('{database}') IS NOT NULL BEGIN " +
            $"ALTER DATABASE [{database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; " +
            $"DROP DATABASE [{database}]; END;";
        await command.ExecuteNonQueryAsync();
    }
}
