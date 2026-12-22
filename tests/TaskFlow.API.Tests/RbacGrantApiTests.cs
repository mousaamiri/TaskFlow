using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow.API.Tests.Infrastructure;
using TaskFlow.Application.Rbac;
using TaskFlow.Domain.Rbac;
using TaskFlow.Infrastructure.Persistence;

namespace TaskFlow.API.Tests;

[Collection(SqlCollection.Name)]
public sealed class RbacGrantApiTests(TaskFlowApiFactory factory)
{
    private static readonly JsonSerializerOptions Json = RbacApi.Json;

    [Fact]
    public async Task Time_limited_grant_authorizes_until_expiry_without_reissuing_the_token()
    {
        await using var rbac = await RbacScope.CreateAsync(factory);
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        var assurance = new TestPrivilegedAssurance();
        using var host = RbacTestHost.Create(factory, assurance, clock);

        var superAdmin = await RbacApi.CreateUserAsync(factory, "SuperAdmin");
        var target = await RbacApi.CreateUserAsync(factory);
        assurance.VerifiedUsers.Add(superAdmin.Id);

        using var adminClient = await TestUsers.CreateClientForUserAsync(host, superAdmin);
        using var targetClient = await TestUsers.CreateClientForUserAsync(host, target);

        Assert.Equal(HttpStatusCode.Forbidden, (await targetClient.PostAsJsonAsync("/api/projects", new { name = "Before" })).StatusCode);

        var create = await adminClient.PostAsJsonAsync($"/api/admin/users/{target.Id}/grants", new
        {
            permissionCode = PermissionCodes.ProjectsCreate,
            reason = "Temporary project creation",
            expiresAtUtc = clock.GetUtcNow().AddHours(1),
        });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);

        // Same token, issued before the grant, now succeeds.
        Assert.Equal(HttpStatusCode.Created, (await targetClient.PostAsJsonAsync("/api/projects", new { name = "During" })).StatusCode);

        // Advance the RBAC clock past expiry; the JWT itself is still valid (validated against wall clock).
        clock.Advance(TimeSpan.FromHours(2));
        Assert.Equal(HttpStatusCode.Forbidden, (await targetClient.PostAsJsonAsync("/api/projects", new { name = "After" })).StatusCode);
    }

    [Fact]
    public async Task Grant_creation_requires_step_up_assurance()
    {
        await using var rbac = await RbacScope.CreateAsync(factory);
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        var assurance = new TestPrivilegedAssurance();
        using var host = RbacTestHost.Create(factory, assurance, clock);

        var superAdmin = await RbacApi.CreateUserAsync(factory, "SuperAdmin");
        var target = await RbacApi.CreateUserAsync(factory);
        using var adminClient = await TestUsers.CreateClientForUserAsync(host, superAdmin);

        var response = await adminClient.PostAsJsonAsync($"/api/admin/users/{target.Id}/grants", new
        {
            permissionCode = PermissionCodes.ProjectsCreate,
            reason = "Needs step-up",
            expiresAtUtc = clock.GetUtcNow().AddHours(1),
        });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("privileged.step_up_required", (await RbacApi.JsonAsync(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Grant_creation_validates_input()
    {
        await using var rbac = await RbacScope.CreateAsync(factory);
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        var assurance = new TestPrivilegedAssurance();
        using var host = RbacTestHost.Create(factory, assurance, clock);

        var superAdmin = await RbacApi.CreateUserAsync(factory, "SuperAdmin");
        var target = await RbacApi.CreateUserAsync(factory);
        assurance.VerifiedUsers.Add(superAdmin.Id);
        using var adminClient = await TestUsers.CreateClientForUserAsync(host, superAdmin);

        var now = clock.GetUtcNow();

        async Task<HttpResponseMessage> PostAsync(object body, Guid? userId = null) =>
            await adminClient.PostAsJsonAsync($"/api/admin/users/{userId ?? target.Id}/grants", body);

        var blankReason = await PostAsync(new { permissionCode = PermissionCodes.ProjectsCreate, reason = " ", expiresAtUtc = now.AddHours(1) });
        Assert.Equal(HttpStatusCode.BadRequest, blankReason.StatusCode);

        var nonUtc = await PostAsync(new
        {
            permissionCode = PermissionCodes.ProjectsCreate,
            reason = "r",
            expiresAtUtc = now.ToOffset(TimeSpan.FromHours(2)).AddHours(1),
        });
        Assert.Equal(HttpStatusCode.BadRequest, nonUtc.StatusCode);
        Assert.Equal("grant.expiry.not_utc", (await RbacApi.JsonAsync(nonUtc)).GetProperty("code").GetString());

        var past = await PostAsync(new { permissionCode = PermissionCodes.ProjectsCreate, reason = "r", expiresAtUtc = now.AddMinutes(-1) });
        Assert.Equal(HttpStatusCode.BadRequest, past.StatusCode);
        Assert.Equal("grant.expiry.not_future", (await RbacApi.JsonAsync(past)).GetProperty("code").GetString());

        var tooFar = await PostAsync(new { permissionCode = PermissionCodes.ProjectsCreate, reason = "r", expiresAtUtc = now.AddDays(31) });
        Assert.Equal(HttpStatusCode.BadRequest, tooFar.StatusCode);
        Assert.Equal("grant.expiry.too_far", (await RbacApi.JsonAsync(tooFar)).GetProperty("code").GetString());

        var administrative = await PostAsync(new { permissionCode = PermissionCodes.RolesAssign, reason = "r", expiresAtUtc = now.AddHours(1) });
        Assert.Equal(HttpStatusCode.BadRequest, administrative.StatusCode);
        Assert.Equal("grant.permission.not_delegable", (await RbacApi.JsonAsync(administrative)).GetProperty("code").GetString());

        var unknown = await PostAsync(new { permissionCode = "Made.Up", reason = "r", expiresAtUtc = now.AddHours(1) });
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);

        var missing = await PostAsync(
            new { permissionCode = PermissionCodes.ProjectsCreate, reason = "r", expiresAtUtc = now.AddHours(1) },
            Guid.NewGuid());
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        var self = await PostAsync(
            new { permissionCode = PermissionCodes.ProjectsCreate, reason = "r", expiresAtUtc = now.AddHours(1) },
            superAdmin.Id);
        Assert.Equal(HttpStatusCode.Forbidden, self.StatusCode);
        Assert.Equal("rbac.self_operation", (await RbacApi.JsonAsync(self)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Duplicate_active_grant_is_rejected_and_concurrent_creation_yields_one()
    {
        await using var rbac = await RbacScope.CreateAsync(factory);
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        var assurance = new TestPrivilegedAssurance();
        using var host = RbacTestHost.Create(factory, assurance, clock);

        var superAdmin = await RbacApi.CreateUserAsync(factory, "SuperAdmin");
        var target = await RbacApi.CreateUserAsync(factory);
        assurance.VerifiedUsers.Add(superAdmin.Id);
        using var adminClient = await TestUsers.CreateClientForUserAsync(host, superAdmin);

        object Body(string code) => new
        {
            permissionCode = code,
            reason = "Duplicate check",
            expiresAtUtc = clock.GetUtcNow().AddHours(1),
        };

        var first = await adminClient.PostAsJsonAsync($"/api/admin/users/{target.Id}/grants", Body(PermissionCodes.ProjectsCreate));
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var duplicate = await adminClient.PostAsJsonAsync($"/api/admin/users/{target.Id}/grants", Body(PermissionCodes.ProjectsCreate));
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal("grant.duplicate_active", (await RbacApi.JsonAsync(duplicate)).GetProperty("code").GetString());

        // Concurrent creation for a different permission must yield exactly one winner.
        var concurrent = await Task.WhenAll(
            adminClient.PostAsJsonAsync($"/api/admin/users/{target.Id}/grants", Body(PermissionCodes.TasksCreate)),
            adminClient.PostAsJsonAsync($"/api/admin/users/{target.Id}/grants", Body(PermissionCodes.TasksCreate)));

        Assert.Equal(1, concurrent.Count(response => response.StatusCode == HttpStatusCode.Created));
        Assert.Equal(1, concurrent.Count(response => response.StatusCode == HttpStatusCode.Conflict));
    }

    [Fact]
    public async Task Grant_revocation_is_immediate_and_repeat_is_conflict()
    {
        await using var rbac = await RbacScope.CreateAsync(factory);
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        var assurance = new TestPrivilegedAssurance();
        using var host = RbacTestHost.Create(factory, assurance, clock);

        var superAdmin = await RbacApi.CreateUserAsync(factory, "SuperAdmin");
        var target = await RbacApi.CreateUserAsync(factory);
        var otherTarget = await RbacApi.CreateUserAsync(factory);
        assurance.VerifiedUsers.Add(superAdmin.Id);
        using var adminClient = await TestUsers.CreateClientForUserAsync(host, superAdmin);
        using var targetClient = await TestUsers.CreateClientForUserAsync(host, target);

        var create = await adminClient.PostAsJsonAsync($"/api/admin/users/{target.Id}/grants", new
        {
            permissionCode = PermissionCodes.ProjectsCreate,
            reason = "Revocable",
            expiresAtUtc = clock.GetUtcNow().AddHours(1),
        });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var grantId = (await RbacApi.JsonAsync(create)).GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.Created, (await targetClient.PostAsJsonAsync("/api/projects", new { name = "Before revoke" })).StatusCode);

        var revoke = await adminClient.DeleteAsync($"/api/admin/users/{target.Id}/grants/{grantId}");
        Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await targetClient.PostAsJsonAsync("/api/projects", new { name = "After revoke" })).StatusCode);

        var repeat = await adminClient.DeleteAsync($"/api/admin/users/{target.Id}/grants/{grantId}");
        Assert.Equal(HttpStatusCode.Conflict, repeat.StatusCode);
        Assert.Equal("grant.already_revoked", (await RbacApi.JsonAsync(repeat)).GetProperty("code").GetString());

        var wrongPair = await adminClient.DeleteAsync($"/api/admin/users/{otherTarget.Id}/grants/{grantId}");
        Assert.Equal(HttpStatusCode.NotFound, wrongPair.StatusCode);

        var grants = await adminClient.GetFromJsonAsync<JsonElement>($"/api/admin/users/{target.Id}/grants", Json);
        var rows = grants.GetProperty("grants").EnumerateArray().ToArray();
        Assert.Single(rows);
        Assert.NotEqual(JsonValueKind.Null, rows[0].GetProperty("revokedAtUtc").ValueKind);
        Assert.Equal(superAdmin.Id, rows[0].GetProperty("revokedBy").GetGuid());
    }

    [Fact]
    public async Task Renewal_after_expiry_closes_the_predecessor_and_keeps_history()
    {
        await using var rbac = await RbacScope.CreateAsync(factory);
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        var assurance = new TestPrivilegedAssurance();
        using var host = RbacTestHost.Create(factory, assurance, clock);

        var superAdmin = await RbacApi.CreateUserAsync(factory, "SuperAdmin");
        var target = await RbacApi.CreateUserAsync(factory);
        assurance.VerifiedUsers.Add(superAdmin.Id);
        using var adminClient = await TestUsers.CreateClientForUserAsync(host, superAdmin);
        using var targetClient = await TestUsers.CreateClientForUserAsync(host, target);

        var first = await adminClient.PostAsJsonAsync($"/api/admin/users/{target.Id}/grants", new
        {
            permissionCode = PermissionCodes.ProjectsCreate,
            reason = "First window",
            expiresAtUtc = clock.GetUtcNow().AddHours(1),
        });
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        clock.Advance(TimeSpan.FromHours(2));

        var second = await adminClient.PostAsJsonAsync($"/api/admin/users/{target.Id}/grants", new
        {
            permissionCode = PermissionCodes.ProjectsCreate,
            reason = "Second window",
            expiresAtUtc = clock.GetUtcNow().AddHours(1),
        });
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);

        Assert.Equal(HttpStatusCode.Created, (await targetClient.PostAsJsonAsync("/api/projects", new { name = "Renewed" })).StatusCode);

        var grants = await adminClient.GetFromJsonAsync<JsonElement>($"/api/admin/users/{target.Id}/grants", Json);
        var rows = grants.GetProperty("grants").EnumerateArray().ToArray();
        Assert.Equal(2, rows.Length);
        Assert.Single(rows, row => row.GetProperty("revokedAtUtc").ValueKind == JsonValueKind.Null);
        Assert.Single(rows, row => row.GetProperty("revokedAtUtc").ValueKind != JsonValueKind.Null);
    }

    [Fact]
    public async Task Administrative_permission_grant_row_is_ignored()
    {
        await using var rbac = await RbacScope.CreateAsync(factory);
        using var host = RbacTestHost.Create(factory, new TestPrivilegedAssurance());
        var user = await RbacApi.CreateUserAsync(factory);

        using (var dbScope = factory.Services.CreateScope())
        {
            var db = dbScope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
            var now = DateTimeOffset.UtcNow;
            db.UserPermissions.Add(UserPermission.Create(
                Guid.NewGuid(),
                user.Id,
                RbacApi.PermissionId(PermissionCodes.RolesAssign),
                Guid.NewGuid(),
                "Malformed direct grant",
                now,
                now.AddHours(1)));
            await db.SaveChangesAsync();
        }

        using var client = await TestUsers.CreateClientForUserAsync(host, user);
        Assert.Empty(await RbacApi.CurrentPermissionsAsync(client));
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/admin/roles")).StatusCode);
    }

    [Fact]
    public async Task Unknown_permission_catalog_row_cannot_grant_anything()
    {
        await using var rbac = await RbacScope.CreateAsync(factory);
        using var host = RbacTestHost.Create(factory, new TestPrivilegedAssurance());
        var viewer = await RbacApi.CreateUserAsync(factory, "Viewer");
        var unknownPermissionId = Guid.NewGuid();

        using (var dbScope = factory.Services.CreateScope())
        {
            var db = dbScope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
            db.Permissions.Add(Permission.Create(unknownPermissionId, "Made.Up", "Unknown permission"));
            db.RolePermissions.Add(new RolePermission(RbacApi.RoleId("Viewer"), unknownPermissionId));
            await db.SaveChangesAsync();
        }

        try
        {
            using var client = await TestUsers.CreateClientForUserAsync(host, viewer);
            var permissions = await RbacApi.CurrentPermissionsAsync(client);
            Assert.DoesNotContain("Made.Up", permissions);
            Assert.Contains(PermissionCodes.ProjectsRead, permissions);
        }
        finally
        {
            using var dbScope = factory.Services.CreateScope();
            var db = dbScope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
            await db.RolePermissions.Where(rp => rp.PermissionId == unknownPermissionId).ExecuteDeleteAsync();
            await db.Permissions.Where(p => p.Id == unknownPermissionId).ExecuteDeleteAsync();
        }
    }
}
