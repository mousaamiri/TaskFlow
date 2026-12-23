using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow.API.Tests.Infrastructure;
using TaskFlow.Application.Common.Security;
using TaskFlow.Application.Rbac;
using TaskFlow.Domain.Rbac;
using TaskFlow.Infrastructure.Identity;
using TaskFlow.Infrastructure.Persistence;

namespace TaskFlow.API.Tests;

[Collection(SqlCollection.Name)]
public sealed class RbacApiTests(TaskFlowApiFactory factory)
{
    private static readonly JsonSerializerOptions Json = RbacApi.Json;

    private static async Task<HttpClient> MintedClientAsync(
        WebApplicationFactory<Program> host,
        ApplicationUser user) =>
        await TestUsers.CreateMintedClientAsync(host, user);

    private static async Task ReMintAsync(
        WebApplicationFactory<Program> host,
        HttpClient client,
        ApplicationUser user)
    {
        var accessVersion = await TestUsers.GetAccessVersionAsync(host, user.Id);
        var sessionId = await TestUsers.CreateSessionAsync(host, user.Id, accessVersion);
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", JwtTestTokens.CreateValid(user.Id, accessVersion, sessionId));
    }

    private static async Task ReloginFreshAsync(HttpClient client, ApplicationUser user)
    {
        // The access-state middleware rejects any request carrying a stale bearer token, including the login
        // call itself, so drop the old header before logging in again.
        client.DefaultRequestHeaders.Authorization = null;
        await TestUsers.ReloginAsync(client, user);
    }

    [Fact]
    public async Task Admin_can_read_roles_and_permissions_catalog()
    {
        using var host = RbacTestHost.Create(factory, new TestPrivilegedAssurance());
        var admin = await RbacApi.CreateUserAsync(factory, "Admin");
        using var client = await MintedClientAsync(host, admin);

        var roles = await client.GetFromJsonAsync<JsonElement>("/api/admin/roles", Json);
        Assert.Equal(6, roles.GetArrayLength());
        var names = roles.EnumerateArray()
            .Select(role => role.GetProperty("name").GetString()!)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(
            ["Admin", "Employee", "ProjectManager", "SuperAdmin", "TeamLeader", "Viewer"],
            names);

        var permissions = await client.GetFromJsonAsync<JsonElement>("/api/admin/permissions", Json);
        Assert.Equal(15, permissions.GetArrayLength());
    }

    [Fact]
    public async Task Missing_token_is_401_and_authenticated_without_role_is_403()
    {
        using var host = RbacTestHost.Create(factory, new TestPrivilegedAssurance());
        using var anonymous = host.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/projects")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync("/api/projects", new { name = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/admin/roles")).StatusCode);

        var user = await RbacApi.CreateUserAsync(factory);
        using var client = await MintedClientAsync(host, user);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/me")).StatusCode);
        Assert.Empty(await RbacApi.CurrentPermissionsAsync(client));
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/projects")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/projects", new { name = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/admin/roles")).StatusCode);
    }

    [Fact]
    public async Task Viewer_can_read_but_cannot_write_projects()
    {
        using var host = RbacTestHost.Create(factory, new TestPrivilegedAssurance());
        var viewer = await RbacApi.CreateUserAsync(factory, "Viewer");
        var manager = await RbacApi.CreateUserAsync(factory, "ProjectManager");
        using var viewerClient = await MintedClientAsync(host, viewer);
        using var managerClient = await MintedClientAsync(host, manager);

        var created = await managerClient.PostAsJsonAsync("/api/projects", new { name = "Readable", description = (string?)null });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var projectId = (await RbacApi.JsonAsync(created)).GetProperty("id").GetGuid();

        // Creating the project bumped the manager's access version; re-mint before adding the member.
        await ReMintAsync(host, managerClient, manager);

        // The viewer is an active local Viewer of the project so the read path can succeed; the write
        // assertions below still prove the global capability (not the local membership) gates writes.
        var addMember = await managerClient.PostAsJsonAsync(
            $"/api/projects/{projectId}/members",
            new { userId = viewer.Id, responsibility = "Viewer" });
        Assert.Equal(HttpStatusCode.Created, addMember.StatusCode);

        // Adding the viewer as a member bumped the viewer's access version; re-mint before the read checks.
        await ReMintAsync(host, viewerClient, viewer);

        Assert.Equal(HttpStatusCode.OK, (await viewerClient.GetAsync("/api/projects")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await viewerClient.GetAsync($"/api/projects/{projectId}")).StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await viewerClient.PostAsJsonAsync("/api/projects", new { name = "Nope" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewerClient.SendAsync(ProjectApiClient.PutJson(
            $"/api/projects/{projectId}",
            new { name = "Hacked", description = (string?)null },
            ifMatch: "\"AAAA\""))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewerClient.SendAsync(ProjectApiClient.Delete($"/api/projects/{projectId}", "\"AAAA\""))).StatusCode);

        // Denied writes leave the record untouched.
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        var stored = await db.Projects.AsNoTracking().SingleAsync(project => project.Id == projectId);
        Assert.Equal("Readable", stored.Name.Value);
    }

    [Fact]
    public async Task Admin_and_superadmin_do_not_get_business_permissions_automatically()
    {
        using var host = RbacTestHost.Create(factory, new TestPrivilegedAssurance());
        foreach (var role in new[] { "Admin", "SuperAdmin" })
        {
            var user = await RbacApi.CreateUserAsync(factory, role);
            using var client = await MintedClientAsync(host, user);

            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/projects")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/projects", new { name = "x" })).StatusCode);
        }
    }

    [Fact]
    public async Task Role_assignment_and_removal_invalidate_old_tokens_and_apply_to_fresh_tokens()
    {
        using var host = RbacTestHost.Create(factory, new TestPrivilegedAssurance());
        var admin = await RbacApi.CreateUserAsync(factory, "Admin");
        var target = await RbacApi.CreateUserAsync(factory);
        using var adminClient = await MintedClientAsync(host, admin);
        using var targetClient = await MintedClientAsync(host, target);

        Assert.Equal(HttpStatusCode.Forbidden, (await targetClient.GetAsync("/api/projects")).StatusCode);

        var assign = await adminClient.PutAsync(
            $"/api/admin/users/{target.Id}/roles/{RbacApi.RoleId("Employee")}",
            content: null);
        Assert.Equal(HttpStatusCode.NoContent, assign.StatusCode);

        // Phase 08: assigning a role bumps the target's access version, so the pre-change token is rejected.
        Assert.Equal(HttpStatusCode.Unauthorized, (await targetClient.GetAsync("/api/projects")).StatusCode);

        // A fresh login now succeeds because decisions read live state.
        await ReloginFreshAsync(targetClient, target);
        Assert.Equal(HttpStatusCode.OK, (await targetClient.GetAsync("/api/projects")).StatusCode);

        var remove = await adminClient.DeleteAsync($"/api/admin/users/{target.Id}/roles/{RbacApi.RoleId("Employee")}");
        Assert.Equal(HttpStatusCode.NoContent, remove.StatusCode);

        // Removing the role bumps the target's access version again, invalidating the token issued after assignment.
        Assert.Equal(HttpStatusCode.Unauthorized, (await targetClient.GetAsync("/api/projects")).StatusCode);

        await ReloginFreshAsync(targetClient, target);
        Assert.Equal(HttpStatusCode.Forbidden, (await targetClient.GetAsync("/api/projects")).StatusCode);
    }

    [Fact]
    public async Task Actor_cannot_change_their_own_roles()
    {
        using var host = RbacTestHost.Create(factory, new TestPrivilegedAssurance());
        var admin = await RbacApi.CreateUserAsync(factory, "Admin");
        using var adminClient = await MintedClientAsync(host, admin);

        var assignSelf = await adminClient.PutAsync(
            $"/api/admin/users/{admin.Id}/roles/{RbacApi.RoleId("Viewer")}",
            content: null);
        Assert.Equal(HttpStatusCode.Forbidden, assignSelf.StatusCode);
        Assert.Equal("rbac.self_operation", (await RbacApi.JsonAsync(assignSelf)).GetProperty("code").GetString());

        var removeSelf = await adminClient.DeleteAsync(
            $"/api/admin/users/{admin.Id}/roles/{RbacApi.RoleId("Admin")}");
        Assert.Equal(HttpStatusCode.Forbidden, removeSelf.StatusCode);
    }

    [Fact]
    public async Task Admin_cannot_assign_privileged_roles_or_manage_privileged_targets()
    {
        using var host = RbacTestHost.Create(factory, new TestPrivilegedAssurance());
        var admin = await RbacApi.CreateUserAsync(factory, "Admin");
        var ordinary = await RbacApi.CreateUserAsync(factory);
        var privilegedTarget = await RbacApi.CreateUserAsync(factory, "Admin");
        using var adminClient = await MintedClientAsync(host, admin);

        var assignPrivileged = await adminClient.PutAsync(
            $"/api/admin/users/{ordinary.Id}/roles/{RbacApi.RoleId("Admin")}",
            content: null);
        Assert.Equal(HttpStatusCode.Forbidden, assignPrivileged.StatusCode);

        // A target that already holds a privileged role is hidden behind 404.
        var managePrivilegedTarget = await adminClient.PutAsync(
            $"/api/admin/users/{privilegedTarget.Id}/roles/{RbacApi.RoleId("Viewer")}",
            content: null);
        Assert.Equal(HttpStatusCode.NotFound, managePrivilegedTarget.StatusCode);
    }

    [Fact]
    public async Task Admin_cannot_edit_privileged_or_own_role_mappings()
    {
        using var host = RbacTestHost.Create(factory, new TestPrivilegedAssurance());
        var admin = await RbacApi.CreateUserAsync(factory, "Admin");
        using var adminClient = await MintedClientAsync(host, admin);

        var adminRole = await adminClient.PutAsync(
            $"/api/admin/roles/{RbacApi.RoleId("Admin")}/permissions/{PermissionCodes.RbacRead}",
            content: null);
        Assert.Equal(HttpStatusCode.Forbidden, adminRole.StatusCode);

        var superAdminRole = await adminClient.PutAsync(
            $"/api/admin/roles/{RbacApi.RoleId("SuperAdmin")}/permissions/{PermissionCodes.RbacRead}",
            content: null);
        Assert.Equal(HttpStatusCode.Forbidden, superAdminRole.StatusCode);
    }

    [Fact]
    public async Task Admin_can_narrow_an_ordinary_role_within_ceiling_but_cannot_widen_it()
    {
        await using var rbac = await RbacScope.CreateAsync(factory);
        using var host = RbacTestHost.Create(factory, new TestPrivilegedAssurance());
        var admin = await RbacApi.CreateUserAsync(factory, "Admin");
        var viewer = await RbacApi.CreateUserAsync(factory, "Viewer");
        using var adminClient = await MintedClientAsync(host, admin);
        using var viewerClient = await MintedClientAsync(host, viewer);

        Assert.Equal(HttpStatusCode.OK, (await viewerClient.GetAsync("/api/projects")).StatusCode);

        var remove = await adminClient.DeleteAsync(
            $"/api/admin/roles/{RbacApi.RoleId("Viewer")}/permissions/{PermissionCodes.ProjectsRead}");
        Assert.Equal(HttpStatusCode.NoContent, remove.StatusCode);

        // Changing a role's permissions bumps every member of that role, so the viewer's token is stale.
        Assert.Equal(HttpStatusCode.Unauthorized, (await viewerClient.GetAsync("/api/projects")).StatusCode);
        await ReMintAsync(host, viewerClient, viewer);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewerClient.GetAsync("/api/projects")).StatusCode);

        var add = await adminClient.PutAsync(
            $"/api/admin/roles/{RbacApi.RoleId("Viewer")}/permissions/{PermissionCodes.ProjectsRead}",
            content: null);
        Assert.Equal(HttpStatusCode.NoContent, add.StatusCode);

        // Adding the permission back bumps the viewer's access version again.
        Assert.Equal(HttpStatusCode.Unauthorized, (await viewerClient.GetAsync("/api/projects")).StatusCode);
        await ReMintAsync(host, viewerClient, viewer);
        Assert.Equal(HttpStatusCode.OK, (await viewerClient.GetAsync("/api/projects")).StatusCode);

        var widen = await adminClient.PutAsync(
            $"/api/admin/roles/{RbacApi.RoleId("Viewer")}/permissions/{PermissionCodes.ProjectsCreate}",
            content: null);
        Assert.Equal(HttpStatusCode.Forbidden, widen.StatusCode);
        Assert.Equal("role_permission.outside_ceiling", (await RbacApi.JsonAsync(widen)).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await viewerClient.PostAsJsonAsync("/api/projects", new { name = "x" })).StatusCode);
    }

    [Fact]
    public async Task Non_admin_cannot_access_admin_endpoints()
    {
        using var host = RbacTestHost.Create(factory, new TestPrivilegedAssurance());
        var manager = await RbacApi.CreateUserAsync(factory, "ProjectManager");
        using var client = await MintedClientAsync(host, manager);

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/admin/roles")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/admin/permissions")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsync(
            $"/api/admin/roles/{RbacApi.RoleId("Viewer")}/permissions/{PermissionCodes.ProjectsRead}",
            content: null)).StatusCode);
    }

    [Fact]
    public async Task Admin_can_inspect_ordinary_targets_but_not_privileged_targets()
    {
        using var host = RbacTestHost.Create(factory, new TestPrivilegedAssurance());
        var admin = await RbacApi.CreateUserAsync(factory, "Admin");
        var otherAdmin = await RbacApi.CreateUserAsync(factory, "Admin");
        var viewer = await RbacApi.CreateUserAsync(factory, "Viewer");
        using var adminClient = await MintedClientAsync(host, admin);

        var roles = await adminClient.GetFromJsonAsync<JsonElement>($"/api/admin/users/{viewer.Id}/roles", Json);
        Assert.Contains(
            roles.GetProperty("roles").EnumerateArray(),
            role => role.GetProperty("name").GetString() == "Viewer");

        var permissions = await adminClient.GetFromJsonAsync<JsonElement>($"/api/admin/users/{viewer.Id}/permissions", Json);
        var codes = permissions.GetProperty("permissions").EnumerateArray().Select(e => e.GetString()).ToArray();
        Assert.Contains(PermissionCodes.ProjectsRead, codes);
        Assert.Contains(PermissionCodes.TasksRead, codes);

        Assert.Equal(HttpStatusCode.NotFound, (await adminClient.GetAsync($"/api/admin/users/{otherAdmin.Id}/permissions")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await adminClient.GetAsync($"/api/admin/users/{otherAdmin.Id}/roles")).StatusCode);
    }

    [Fact]
    public async Task Out_of_ceiling_mapping_row_is_ignored_by_decisions_and_views()
    {
        await using var rbac = await RbacScope.CreateAsync(factory);
        using var host = RbacTestHost.Create(factory, new TestPrivilegedAssurance());
        var admin = await RbacApi.CreateUserAsync(factory, "Admin");
        var viewer = await RbacApi.CreateUserAsync(factory, "Viewer");

        using (var dbScope = factory.Services.CreateScope())
        {
            var db = dbScope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
            db.RolePermissions.Add(new RolePermission(
                RbacApi.RoleId("Viewer"),
                RbacApi.PermissionId(PermissionCodes.ProjectsCreate)));
            await db.SaveChangesAsync();
        }

        using var adminClient = await MintedClientAsync(host, admin);
        using var viewerClient = await MintedClientAsync(host, viewer);

        var rolePermissions = await adminClient.GetFromJsonAsync<JsonElement>(
            $"/api/admin/roles/{RbacApi.RoleId("Viewer")}/permissions",
            Json);
        var codes = rolePermissions.GetProperty("permissions").EnumerateArray().Select(e => e.GetString()).ToArray();
        Assert.DoesNotContain(PermissionCodes.ProjectsCreate, codes);

        Assert.Equal(HttpStatusCode.Forbidden, (await viewerClient.PostAsJsonAsync("/api/projects", new { name = "x" })).StatusCode);
    }

    [Fact]
    public async Task Token_role_and_permission_claims_do_not_grant_capabilities()
    {
        using var host = RbacTestHost.Create(factory, new TestPrivilegedAssurance());
        var user = await RbacApi.CreateUserAsync(factory);
        var accessVersion = await TestUsers.GetAccessVersionAsync(host, user.Id);
        var sessionId = await TestUsers.CreateSessionAsync(host, user.Id, accessVersion);
        var token = JwtTestTokens.CreateWithClaims(
            user.Id,
            new Dictionary<string, object>
            {
                ["role"] = "SuperAdmin",
                [CustomClaimTypes.Role] = "SuperAdmin",
                ["permission"] = PermissionCodes.ProjectsCreate,
            },
            accessVersion,
            sessionId);

        using var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/projects", new { name = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/admin/roles")).StatusCode);
        Assert.Empty(await RbacApi.CurrentPermissionsAsync(client));
    }

    [Fact]
    public async Task Me_claims_snapshot_is_distinct_from_live_permissions()
    {
        using var host = RbacTestHost.Create(factory, new TestPrivilegedAssurance());
        var user = await RbacApi.CreateUserAsync(factory, "Viewer");
        // Real login is required here: /api/me exposes role claims from the token, which minted tokens omit.
        using var client = await TestUsers.CreateClientForUserAsync(host, user);

        var me = await client.GetFromJsonAsync<JsonElement>("/api/me", Json);
        var roles = me.GetProperty("roles").EnumerateArray().Select(e => e.GetString()).ToArray();
        Assert.Contains("Viewer", roles);

        var permissions = await RbacApi.CurrentPermissionsAsync(client);
        Assert.Contains(PermissionCodes.ProjectsRead, permissions);
        Assert.Contains(PermissionCodes.TasksRead, permissions);
        Assert.DoesNotContain(PermissionCodes.ProjectsCreate, permissions);
    }
}
