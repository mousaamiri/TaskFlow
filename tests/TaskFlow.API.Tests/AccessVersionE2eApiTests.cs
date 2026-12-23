using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow.API.Tests.Infrastructure;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Rbac;
using TaskFlow.Infrastructure.Identity;
using TaskFlow.Infrastructure.Persistence;

namespace TaskFlow.API.Tests;

[Collection(SqlCollection.Name)]
public sealed class AccessVersionE2eApiTests(TaskFlowApiFactory factory)
{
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

    private static async Task AssertUnauthorizedAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("auth.unauthorized", document.RootElement.GetProperty("code").GetString());
    }

    private static async Task AssertForbiddenAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    private static async Task<Guid> CreateProjectAsync(HttpClient client, string name)
    {
        using var response = await client.PostAsJsonAsync(
            "/api/projects",
            new { name, description = (string?)null });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await RbacApi.JsonAsync(response)).GetProperty("id").GetGuid();
    }

    private static async Task<string> GetMemberEtagAsync(
        HttpClient client,
        Guid projectId,
        Guid userId,
        bool? isActive = null)
    {
        var url = $"/api/projects/{projectId}/members?pageSize=100";
        if (isActive is { } active)
        {
            url += $"&isActive={active.ToString().ToLowerInvariant()}";
        }

        using var response = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await RbacApi.JsonAsync(response);
        var member = json.GetProperty("items").EnumerateArray()
            .Single(item => item.GetProperty("userId").GetGuid() == userId);
        return member.GetProperty("etag").GetString()!;
    }

    private async Task<long> VersionAsync(Guid userId) =>
        await TestUsers.GetAccessVersionAsync(factory, userId);

    private async Task RemoveAllSuperAdminsAsync()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        var roleId = RbacApi.RoleId(RbacCatalog.SuperAdmin);
        await db.UserRoles.Where(userRole => userRole.RoleId == roleId).ExecuteDeleteAsync();
    }

    [Fact]
    public async Task Role_assignment_and_removal_invalidate_only_the_target()
    {
        using var host = RbacTestHost.Create(factory, new TestPrivilegedAssurance());
        var admin = await RbacApi.CreateUserAsync(factory, "Admin");
        var target = await RbacApi.CreateUserAsync(factory);
        var unrelated = await RbacApi.CreateUserAsync(factory, "Employee");
        using var adminClient = await MintedClientAsync(host, admin);
        using var targetClient = await MintedClientAsync(host, target);
        using var unrelatedClient = await MintedClientAsync(host, unrelated);
        var targetVersion = await VersionAsync(target.Id);
        var unrelatedVersion = await VersionAsync(unrelated.Id);

        using (var before = await targetClient.GetAsync("/api/projects"))
        {
            await AssertForbiddenAsync(before);
        }

        using (var assign = await adminClient.PutAsync(
            $"/api/admin/users/{target.Id}/roles/{RbacApi.RoleId("Employee")}",
            content: null))
        {
            Assert.Equal(HttpStatusCode.NoContent, assign.StatusCode);
        }

        using (var stale = await targetClient.GetAsync("/api/me"))
        {
            await AssertUnauthorizedAsync(stale);
        }

        using (var unaffected = await unrelatedClient.GetAsync("/api/me"))
        {
            Assert.Equal(HttpStatusCode.OK, unaffected.StatusCode);
        }

        await ReMintAsync(host, targetClient, target);
        using (var fresh = await targetClient.GetAsync("/api/projects"))
        {
            Assert.Equal(HttpStatusCode.OK, fresh.StatusCode);
        }

        using (var remove = await adminClient.DeleteAsync(
            $"/api/admin/users/{target.Id}/roles/{RbacApi.RoleId("Employee")}"))
        {
            Assert.Equal(HttpStatusCode.NoContent, remove.StatusCode);
        }

        using (var stale = await targetClient.GetAsync("/api/me"))
        {
            await AssertUnauthorizedAsync(stale);
        }

        using (var unaffected = await unrelatedClient.GetAsync("/api/me"))
        {
            Assert.Equal(HttpStatusCode.OK, unaffected.StatusCode);
        }

        await ReMintAsync(host, targetClient, target);
        using (var fresh = await targetClient.GetAsync("/api/projects"))
        {
            await AssertForbiddenAsync(fresh);
        }

        Assert.Equal(targetVersion + 2, await VersionAsync(target.Id));
        Assert.Equal(unrelatedVersion, await VersionAsync(unrelated.Id));
    }

    [Fact]
    public async Task Role_permission_changes_invalidate_all_role_members_but_not_unrelated_users()
    {
        await using var rbac = await RbacScope.CreateAsync(factory);
        using var host = RbacTestHost.Create(factory, new TestPrivilegedAssurance());
        var admin = await RbacApi.CreateUserAsync(factory, "Admin");
        var employeeA = await RbacApi.CreateUserAsync(factory, "Employee");
        var employeeB = await RbacApi.CreateUserAsync(factory, "Employee");
        var viewer = await RbacApi.CreateUserAsync(factory, "Viewer");
        using var adminClient = await MintedClientAsync(host, admin);
        using var employeeAClient = await MintedClientAsync(host, employeeA);
        using var employeeBClient = await MintedClientAsync(host, employeeB);
        using var viewerClient = await MintedClientAsync(host, viewer);
        var employeeAVersion = await VersionAsync(employeeA.Id);
        var employeeBVersion = await VersionAsync(employeeB.Id);
        var viewerVersion = await VersionAsync(viewer.Id);

        using (var remove = await adminClient.DeleteAsync(
            $"/api/admin/roles/{RbacApi.RoleId("Employee")}/permissions/{PermissionCodes.ProjectsRead}"))
        {
            Assert.Equal(HttpStatusCode.NoContent, remove.StatusCode);
        }

        using (var staleA = await employeeAClient.GetAsync("/api/me"))
        {
            await AssertUnauthorizedAsync(staleA);
        }

        using (var staleB = await employeeBClient.GetAsync("/api/me"))
        {
            await AssertUnauthorizedAsync(staleB);
        }

        using (var unaffected = await viewerClient.GetAsync("/api/me"))
        {
            Assert.Equal(HttpStatusCode.OK, unaffected.StatusCode);
        }

        await ReMintAsync(host, employeeAClient, employeeA);
        await ReMintAsync(host, employeeBClient, employeeB);
        using (var deniedA = await employeeAClient.GetAsync("/api/projects"))
        {
            await AssertForbiddenAsync(deniedA);
        }

        using (var deniedB = await employeeBClient.GetAsync("/api/projects"))
        {
            await AssertForbiddenAsync(deniedB);
        }

        using (var allowedViewer = await viewerClient.GetAsync("/api/projects"))
        {
            Assert.Equal(HttpStatusCode.OK, allowedViewer.StatusCode);
        }

        using (var add = await adminClient.PutAsync(
            $"/api/admin/roles/{RbacApi.RoleId("Employee")}/permissions/{PermissionCodes.ProjectsRead}",
            content: null))
        {
            Assert.Equal(HttpStatusCode.NoContent, add.StatusCode);
        }

        using (var staleA = await employeeAClient.GetAsync("/api/me"))
        {
            await AssertUnauthorizedAsync(staleA);
        }

        using (var staleB = await employeeBClient.GetAsync("/api/me"))
        {
            await AssertUnauthorizedAsync(staleB);
        }

        using (var unaffected = await viewerClient.GetAsync("/api/me"))
        {
            Assert.Equal(HttpStatusCode.OK, unaffected.StatusCode);
        }

        await ReMintAsync(host, employeeAClient, employeeA);
        await ReMintAsync(host, employeeBClient, employeeB);
        using (var allowedA = await employeeAClient.GetAsync("/api/projects"))
        {
            Assert.Equal(HttpStatusCode.OK, allowedA.StatusCode);
        }

        using (var allowedB = await employeeBClient.GetAsync("/api/projects"))
        {
            Assert.Equal(HttpStatusCode.OK, allowedB.StatusCode);
        }

        Assert.Equal(employeeAVersion + 2, await VersionAsync(employeeA.Id));
        Assert.Equal(employeeBVersion + 2, await VersionAsync(employeeB.Id));
        Assert.Equal(viewerVersion, await VersionAsync(viewer.Id));
    }

    [Fact]
    public async Task Direct_grant_and_revoke_invalidate_only_the_target()
    {
        await using var rbac = await RbacScope.CreateAsync(factory);
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        var assurance = new TestPrivilegedAssurance();
        using var host = RbacTestHost.Create(factory, assurance, clock);
        var superAdmin = await RbacApi.CreateUserAsync(factory, "SuperAdmin");
        var target = await RbacApi.CreateUserAsync(factory);
        var unrelated = await RbacApi.CreateUserAsync(factory, "Employee");
        assurance.VerifiedUsers.Add(superAdmin.Id);
        using var adminClient = await MintedClientAsync(host, superAdmin);
        using var targetClient = await MintedClientAsync(host, target);
        using var unrelatedClient = await MintedClientAsync(host, unrelated);
        var targetVersion = await VersionAsync(target.Id);
        var unrelatedVersion = await VersionAsync(unrelated.Id);

        Guid grantId;
        using (var create = await adminClient.PostAsJsonAsync(
            $"/api/admin/users/{target.Id}/grants",
            new
            {
                permissionCode = PermissionCodes.ProjectsCreate,
                reason = "Phase 08 direct grant",
                expiresAtUtc = clock.GetUtcNow().AddHours(1),
            }))
        {
            Assert.Equal(HttpStatusCode.Created, create.StatusCode);
            grantId = (await RbacApi.JsonAsync(create)).GetProperty("id").GetGuid();
        }

        using (var stale = await targetClient.GetAsync("/api/me"))
        {
            await AssertUnauthorizedAsync(stale);
        }

        using (var unaffected = await unrelatedClient.GetAsync("/api/me"))
        {
            Assert.Equal(HttpStatusCode.OK, unaffected.StatusCode);
        }

        await ReMintAsync(host, targetClient, target);
        Assert.Contains(PermissionCodes.ProjectsCreate, await RbacApi.CurrentPermissionsAsync(targetClient));

        using (var revoke = await adminClient.DeleteAsync($"/api/admin/users/{target.Id}/grants/{grantId}"))
        {
            Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);
        }

        using (var stale = await targetClient.GetAsync("/api/me"))
        {
            await AssertUnauthorizedAsync(stale);
        }

        using (var unaffected = await unrelatedClient.GetAsync("/api/me"))
        {
            Assert.Equal(HttpStatusCode.OK, unaffected.StatusCode);
        }

        await ReMintAsync(host, targetClient, target);
        Assert.DoesNotContain(PermissionCodes.ProjectsCreate, await RbacApi.CurrentPermissionsAsync(targetClient));
        Assert.Equal(targetVersion + 2, await VersionAsync(target.Id));
        Assert.Equal(unrelatedVersion, await VersionAsync(unrelated.Id));
    }

    [Fact]
    public async Task Temporary_grant_expiry_keeps_jwt_valid_but_revokes_permission_without_version_bump()
    {
        await using var rbac = await RbacScope.CreateAsync(factory);
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        var assurance = new TestPrivilegedAssurance();
        using var host = RbacTestHost.Create(factory, assurance, clock);
        var superAdmin = await RbacApi.CreateUserAsync(factory, "SuperAdmin");
        var target = await RbacApi.CreateUserAsync(factory);
        assurance.VerifiedUsers.Add(superAdmin.Id);
        using var adminClient = await MintedClientAsync(host, superAdmin);
        using var targetClient = await MintedClientAsync(host, target);

        using (var create = await adminClient.PostAsJsonAsync(
            $"/api/admin/users/{target.Id}/grants",
            new
            {
                permissionCode = PermissionCodes.ProjectsCreate,
                reason = "Temporary project creation",
                expiresAtUtc = clock.GetUtcNow().AddHours(1),
            }))
        {
            Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        }

        await ReMintAsync(host, targetClient, target);
        Assert.Contains(PermissionCodes.ProjectsCreate, await RbacApi.CurrentPermissionsAsync(targetClient));
        var versionBeforeExpiry = await VersionAsync(target.Id);

        clock.Advance(TimeSpan.FromHours(2));

        using (var me = await targetClient.GetAsync("/api/me"))
        {
            Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        }

        using (var denied = await targetClient.PostAsJsonAsync(
            "/api/projects",
            new { name = "After expiry", description = (string?)null }))
        {
            await AssertForbiddenAsync(denied);
        }

        Assert.Equal(versionBeforeExpiry, await VersionAsync(target.Id));
    }

    [Fact]
    public async Task Membership_lifecycle_invalidates_the_target_and_preserves_other_tokens()
    {
        using var host = RbacTestHost.Create(factory, new TestPrivilegedAssurance());
        var manager = await RbacApi.CreateUserAsync(factory, RbacCatalog.ProjectManager);
        var target = await RbacApi.CreateUserAsync(factory, RbacCatalog.Employee);
        var unrelated = await RbacApi.CreateUserAsync(factory, RbacCatalog.Employee);
        using var managerClient = await MintedClientAsync(host, manager);
        using var targetClient = await MintedClientAsync(host, target);
        using var unrelatedClient = await MintedClientAsync(host, unrelated);
        var managerVersion = await VersionAsync(manager.Id);
        var targetVersion = await VersionAsync(target.Id);
        var unrelatedVersion = await VersionAsync(unrelated.Id);

        var projectId = await CreateProjectAsync(managerClient, "Membership lifecycle");
        using (var staleManager = await managerClient.GetAsync("/api/me"))
        {
            await AssertUnauthorizedAsync(staleManager);
        }

        await ReMintAsync(host, managerClient, manager);
        Assert.Equal(managerVersion + 1, await VersionAsync(manager.Id));

        using (var add = await managerClient.PostAsJsonAsync(
            $"/api/projects/{projectId}/members",
            new { userId = target.Id, responsibility = RbacCatalog.Employee }))
        {
            Assert.Equal(HttpStatusCode.Created, add.StatusCode);
        }

        using (var staleTarget = await targetClient.GetAsync("/api/me"))
        {
            await AssertUnauthorizedAsync(staleTarget);
        }

        using (var unaffected = await unrelatedClient.GetAsync("/api/me"))
        {
            Assert.Equal(HttpStatusCode.OK, unaffected.StatusCode);
        }

        await ReMintAsync(host, targetClient, target);
        using (var visible = await targetClient.GetAsync($"/api/projects/{projectId}"))
        {
            Assert.Equal(HttpStatusCode.OK, visible.StatusCode);
        }

        var etag = await GetMemberEtagAsync(managerClient, projectId, target.Id);
        using (var changeRole = await managerClient.SendAsync(ProjectApiClient.PutJson(
            $"/api/projects/{projectId}/members/{target.Id}/role",
            new { responsibility = RbacCatalog.Viewer },
            etag)))
        {
            Assert.Equal(HttpStatusCode.NoContent, changeRole.StatusCode);
        }

        using (var staleTarget = await targetClient.GetAsync("/api/me"))
        {
            await AssertUnauthorizedAsync(staleTarget);
        }

        using (var unaffected = await unrelatedClient.GetAsync("/api/me"))
        {
            Assert.Equal(HttpStatusCode.OK, unaffected.StatusCode);
        }

        await ReMintAsync(host, targetClient, target);
        using (var visible = await targetClient.GetAsync($"/api/projects/{projectId}"))
        {
            Assert.Equal(HttpStatusCode.OK, visible.StatusCode);
        }

        etag = await GetMemberEtagAsync(managerClient, projectId, target.Id);
        using (var deactivate = await managerClient.SendAsync(
            ProjectApiClient.Delete($"/api/projects/{projectId}/members/{target.Id}", etag)))
        {
            Assert.Equal(HttpStatusCode.NoContent, deactivate.StatusCode);
        }

        using (var staleTarget = await targetClient.GetAsync("/api/me"))
        {
            await AssertUnauthorizedAsync(staleTarget);
        }

        using (var unaffected = await unrelatedClient.GetAsync("/api/me"))
        {
            Assert.Equal(HttpStatusCode.OK, unaffected.StatusCode);
        }

        await ReMintAsync(host, targetClient, target);
        using (var hidden = await targetClient.GetAsync($"/api/projects/{projectId}"))
        {
            Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        }

        etag = await GetMemberEtagAsync(managerClient, projectId, target.Id, isActive: false);
        using (var reactivate = await managerClient.SendAsync(ResourceScenario.PostJson(
            $"/api/projects/{projectId}/members",
            new { userId = target.Id, responsibility = RbacCatalog.Employee },
            etag)))
        {
            Assert.Equal(HttpStatusCode.Created, reactivate.StatusCode);
        }

        using (var staleTarget = await targetClient.GetAsync("/api/me"))
        {
            await AssertUnauthorizedAsync(staleTarget);
        }

        using (var unaffected = await unrelatedClient.GetAsync("/api/me"))
        {
            Assert.Equal(HttpStatusCode.OK, unaffected.StatusCode);
        }

        await ReMintAsync(host, targetClient, target);
        using (var visible = await targetClient.GetAsync($"/api/projects/{projectId}"))
        {
            Assert.Equal(HttpStatusCode.OK, visible.StatusCode);
        }

        Assert.Equal(targetVersion + 4, await VersionAsync(target.Id));
        Assert.Equal(unrelatedVersion, await VersionAsync(unrelated.Id));
        Assert.Equal(managerVersion + 1, await VersionAsync(manager.Id));
    }

    [Fact]
    public async Task Project_creation_invalidates_only_the_creator()
    {
        using var host = RbacTestHost.Create(factory, new TestPrivilegedAssurance());
        var manager = await RbacApi.CreateUserAsync(factory, RbacCatalog.ProjectManager);
        var unrelated = await RbacApi.CreateUserAsync(factory, RbacCatalog.Employee);
        using var managerClient = await MintedClientAsync(host, manager);
        using var unrelatedClient = await MintedClientAsync(host, unrelated);
        var managerVersion = await VersionAsync(manager.Id);
        var unrelatedVersion = await VersionAsync(unrelated.Id);

        var projectId = await CreateProjectAsync(managerClient, "Creator invalidation");

        using (var stale = await managerClient.GetAsync("/api/me"))
        {
            await AssertUnauthorizedAsync(stale);
        }

        using (var unaffected = await unrelatedClient.GetAsync("/api/me"))
        {
            Assert.Equal(HttpStatusCode.OK, unaffected.StatusCode);
        }

        await ReMintAsync(host, managerClient, manager);
        using (var visible = await managerClient.GetAsync($"/api/projects/{projectId}"))
        {
            Assert.Equal(HttpStatusCode.OK, visible.StatusCode);
        }

        Assert.Equal(managerVersion + 1, await VersionAsync(manager.Id));
        Assert.Equal(unrelatedVersion, await VersionAsync(unrelated.Id));
    }

    [Fact]
    public async Task Account_status_changes_invalidate_tokens_and_reactivation_does_not_resurrect_them()
    {
        using var host = RbacTestHost.Create(factory, new TestPrivilegedAssurance());
        var user = await RbacApi.CreateUserAsync(factory);
        using var client = await MintedClientAsync(host, user);
        var initialVersion = await VersionAsync(user.Id);

        using (var scope = host.Services.CreateScope())
        {
            var status = scope.ServiceProvider.GetRequiredService<IAccountStatusService>();
            Assert.True((await status.SetActiveAsync(user.Id, false, CancellationToken.None)).IsSuccess);
        }

        using (var disabled = await client.GetAsync("/api/me"))
        {
            await AssertUnauthorizedAsync(disabled);
        }

        using (var scope = host.Services.CreateScope())
        {
            var status = scope.ServiceProvider.GetRequiredService<IAccountStatusService>();
            Assert.True((await status.SetActiveAsync(user.Id, true, CancellationToken.None)).IsSuccess);
        }

        using (var stale = await client.GetAsync("/api/me"))
        {
            await AssertUnauthorizedAsync(stale);
        }

        Assert.Equal(initialVersion + 2, await VersionAsync(user.Id));
        await ReMintAsync(host, client, user);
        using (var fresh = await client.GetAsync("/api/me"))
        {
            Assert.Equal(HttpStatusCode.OK, fresh.StatusCode);
        }
    }

    [Fact]
    public async Task No_op_and_rejected_operations_do_not_bump_access_version()
    {
        using var host = RbacTestHost.Create(factory, new TestPrivilegedAssurance());
        var manager = await RbacApi.CreateUserAsync(factory, RbacCatalog.ProjectManager);
        var target = await RbacApi.CreateUserAsync(factory, RbacCatalog.Employee);
        var unrelated = await RbacApi.CreateUserAsync(factory, RbacCatalog.Employee);
        using var managerClient = await MintedClientAsync(host, manager);
        using var targetClient = await MintedClientAsync(host, target);
        using var unrelatedClient = await MintedClientAsync(host, unrelated);

        var projectId = await CreateProjectAsync(managerClient, "No-op checks");
        await ReMintAsync(host, managerClient, manager);
        var managerVersion = await VersionAsync(manager.Id);
        var targetVersion = await VersionAsync(target.Id);
        var unrelatedVersion = await VersionAsync(unrelated.Id);

        using (var add = await managerClient.PostAsJsonAsync(
            $"/api/projects/{projectId}/members",
            new { userId = target.Id, responsibility = RbacCatalog.Employee }))
        {
            Assert.Equal(HttpStatusCode.Created, add.StatusCode);
        }

        await ReMintAsync(host, targetClient, target);
        var targetVersionAfterAdd = await VersionAsync(target.Id);
        Assert.Equal(targetVersion + 1, targetVersionAfterAdd);

        using (var duplicate = await managerClient.PostAsJsonAsync(
            $"/api/projects/{projectId}/members",
            new { userId = target.Id, responsibility = RbacCatalog.Employee }))
        {
            Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        }

        var etag = await GetMemberEtagAsync(managerClient, projectId, target.Id);
        using (var sameRole = await managerClient.SendAsync(ProjectApiClient.PutJson(
            $"/api/projects/{projectId}/members/{target.Id}/role",
            new { responsibility = RbacCatalog.Employee },
            etag)))
        {
            Assert.Equal(HttpStatusCode.Conflict, sameRole.StatusCode);
        }

        using (var selfDeactivate = await managerClient.SendAsync(
            ProjectApiClient.Delete($"/api/projects/{projectId}/members/{manager.Id}", etag)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, selfDeactivate.StatusCode);
        }

        using (var blankProject = await managerClient.PostAsJsonAsync(
            "/api/projects",
            new { name = " ", description = (string?)null }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, blankProject.StatusCode);
        }

        using (var unauthorized = await unrelatedClient.PostAsJsonAsync(
            "/api/projects",
            new { name = "Forbidden", description = (string?)null }))
        {
            await AssertForbiddenAsync(unauthorized);
        }

        using (var read = await managerClient.GetAsync($"/api/projects/{projectId}"))
        {
            Assert.Equal(HttpStatusCode.OK, read.StatusCode);
            var projectEtag = read.Headers.ETag?.Tag ?? throw new InvalidOperationException("Missing ETag.");
            using var update = await managerClient.SendAsync(ProjectApiClient.PutJson(
                $"/api/projects/{projectId}",
                new { name = "Renamed", description = (string?)null },
                projectEtag));
            Assert.Equal(HttpStatusCode.NoContent, update.StatusCode);
        }

        using (var task = await managerClient.PostAsJsonAsync(
            $"/api/projects/{projectId}/tasks",
            new
            {
                title = "Ordinary task",
                description = (string?)null,
                assigneeId = (Guid?)null,
                dueAtUtc = (DateTimeOffset?)null,
            }))
        {
            Assert.Equal(HttpStatusCode.Created, task.StatusCode);
        }

        Assert.Equal(managerVersion, await VersionAsync(manager.Id));
        Assert.Equal(targetVersionAfterAdd, await VersionAsync(target.Id));
        Assert.Equal(unrelatedVersion, await VersionAsync(unrelated.Id));
        using (var managerStillValid = await managerClient.GetAsync("/api/me"))
        {
            Assert.Equal(HttpStatusCode.OK, managerStillValid.StatusCode);
        }
    }

    [Fact]
    public async Task Setting_account_status_to_its_current_value_does_not_bump_access_version()
    {
        using var host = RbacTestHost.Create(factory, new TestPrivilegedAssurance());
        var user = await RbacApi.CreateUserAsync(factory);
        using var client = await MintedClientAsync(host, user);
        var initialVersion = await VersionAsync(user.Id);

        using (var scope = host.Services.CreateScope())
        {
            var status = scope.ServiceProvider.GetRequiredService<IAccountStatusService>();
            Assert.True((await status.SetActiveAsync(user.Id, true, CancellationToken.None)).IsSuccess);
        }

        Assert.Equal(initialVersion, await VersionAsync(user.Id));
        using (var stillValid = await client.GetAsync("/api/me"))
        {
            Assert.Equal(HttpStatusCode.OK, stillValid.StatusCode);
        }

        using (var scope = host.Services.CreateScope())
        {
            var status = scope.ServiceProvider.GetRequiredService<IAccountStatusService>();
            Assert.True((await status.SetActiveAsync(user.Id, false, CancellationToken.None)).IsSuccess);
        }

        var disabledVersion = await VersionAsync(user.Id);
        Assert.Equal(initialVersion + 1, disabledVersion);

        using (var scope = host.Services.CreateScope())
        {
            var status = scope.ServiceProvider.GetRequiredService<IAccountStatusService>();
            Assert.True((await status.SetActiveAsync(user.Id, false, CancellationToken.None)).IsSuccess);
        }

        Assert.Equal(disabledVersion, await VersionAsync(user.Id));
    }

    [Fact]
    public async Task Removing_a_role_the_user_does_not_hold_does_not_bump_access_version()
    {
        using var host = RbacTestHost.Create(factory, new TestPrivilegedAssurance());
        var admin = await RbacApi.CreateUserAsync(factory, "Admin");
        var target = await RbacApi.CreateUserAsync(factory);
        using var adminClient = await MintedClientAsync(host, admin);
        using var targetClient = await MintedClientAsync(host, target);
        var initialVersion = await VersionAsync(target.Id);

        using (var remove = await adminClient.DeleteAsync(
            $"/api/admin/users/{target.Id}/roles/{RbacApi.RoleId("Employee")}"))
        {
            Assert.Equal(HttpStatusCode.NotFound, remove.StatusCode);
            Assert.Equal("role.not_assigned", (await RbacApi.JsonAsync(remove)).GetProperty("code").GetString());
        }

        Assert.Equal(initialVersion, await VersionAsync(target.Id));
        using (var stillValid = await targetClient.GetAsync("/api/me"))
        {
            Assert.Equal(HttpStatusCode.OK, stillValid.StatusCode);
        }
    }

    [Fact]
    public async Task Real_login_flow_invalidates_stale_tokens_after_membership_change()
    {
        using var host = RbacTestHost.Create(factory, new TestPrivilegedAssurance());
        var manager = await RbacApi.CreateUserAsync(factory, RbacCatalog.ProjectManager);
        var target = await RbacApi.CreateUserAsync(factory, RbacCatalog.Employee);
        using var managerClient = await MintedClientAsync(host, manager);
        using var targetClient = host.CreateClient();

        Guid projectId;
        using (var create = await managerClient.PostAsJsonAsync(
            "/api/projects",
            new { name = "Real login flow", description = (string?)null }))
        {
            Assert.Equal(HttpStatusCode.Created, create.StatusCode);
            projectId = (await RbacApi.JsonAsync(create)).GetProperty("id").GetGuid();
        }

        await ReMintAsync(host, managerClient, manager);
        using (var add = await managerClient.PostAsJsonAsync(
            $"/api/projects/{projectId}/members",
            new { userId = target.Id, responsibility = RbacCatalog.Employee }))
        {
            Assert.Equal(HttpStatusCode.Created, add.StatusCode);
        }

        await TestUsers.ReloginAsync(targetClient, target);
        using (var visible = await targetClient.GetAsync($"/api/projects/{projectId}"))
        {
            Assert.Equal(HttpStatusCode.OK, visible.StatusCode);
        }

        var etag = await GetMemberEtagAsync(managerClient, projectId, target.Id);
        using (var deactivate = await managerClient.SendAsync(
            ProjectApiClient.Delete($"/api/projects/{projectId}/members/{target.Id}", etag)))
        {
            Assert.Equal(HttpStatusCode.NoContent, deactivate.StatusCode);
        }

        using (var staleMe = await targetClient.GetAsync("/api/me"))
        {
            await AssertUnauthorizedAsync(staleMe);
        }

        using (var staleProject = await targetClient.GetAsync($"/api/projects/{projectId}"))
        {
            await AssertUnauthorizedAsync(staleProject);
        }

        await TestUsers.ReloginAsync(targetClient, target);
        using (var me = await targetClient.GetAsync("/api/me"))
        {
            Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        }

        using (var hidden = await targetClient.GetAsync($"/api/projects/{projectId}"))
        {
            Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        }
    }

    [Fact]
    public async Task Real_login_flow_invalidates_stale_tokens_after_role_permission_change()
    {
        using var host = RbacTestHost.Create(factory, new TestPrivilegedAssurance());
        await using var rbac = await RbacScope.CreateAsync(factory);
        var admin = await RbacApi.CreateUserAsync(factory, "Admin");
        var member = await RbacApi.CreateUserAsync(factory, RbacCatalog.Employee);
        using var adminClient = await MintedClientAsync(host, admin);
        using var memberClient = host.CreateClient();

        var tokenA = await TestUsers.LoginAsync(memberClient, member);
        memberClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokenA);
        var versionBefore = await VersionAsync(member.Id);
        using (var ok = await memberClient.GetAsync("/api/me"))
        {
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        }

        using (var remove = await adminClient.DeleteAsync(
            $"/api/admin/roles/{RbacApi.RoleId(RbacCatalog.Employee)}/permissions/{PermissionCodes.ProjectsRead}"))
        {
            Assert.Equal(HttpStatusCode.NoContent, remove.StatusCode);
        }

        Assert.Equal(versionBefore + 1, await VersionAsync(member.Id));
        using (var stale = await memberClient.GetAsync("/api/me"))
        {
            await AssertUnauthorizedAsync(stale);
        }

        await TestUsers.ReloginAsync(memberClient, member);
        using (var fresh = await memberClient.GetAsync("/api/me"))
        {
            Assert.Equal(HttpStatusCode.OK, fresh.StatusCode);
        }
    }

    [Fact]
    public async Task Project_deletion_invalidates_all_active_members_only()
    {
        using var host = RbacTestHost.Create(factory, new TestPrivilegedAssurance());
        var manager = await RbacApi.CreateUserAsync(factory, RbacCatalog.ProjectManager);
        var activeMember = await RbacApi.CreateUserAsync(factory, RbacCatalog.Employee);
        var inactiveMember = await RbacApi.CreateUserAsync(factory, RbacCatalog.Employee);
        var unrelated = await RbacApi.CreateUserAsync(factory, RbacCatalog.Employee);
        using var managerClient = await MintedClientAsync(host, manager);
        using var activeClient = await MintedClientAsync(host, activeMember);
        using var inactiveClient = await MintedClientAsync(host, inactiveMember);
        using var unrelatedClient = await MintedClientAsync(host, unrelated);

        var projectId = await CreateProjectAsync(managerClient, "Deletion fan-out");
        await ReMintAsync(host, managerClient, manager);

        foreach (var member in new[] { activeMember, inactiveMember })
        {
            using var add = await managerClient.PostAsJsonAsync(
                $"/api/projects/{projectId}/members",
                new { userId = member.Id, responsibility = RbacCatalog.Employee });
            Assert.Equal(HttpStatusCode.Created, add.StatusCode);
        }

        var inactiveEtag = await GetMemberEtagAsync(managerClient, projectId, inactiveMember.Id);
        using (var deactivate = await managerClient.SendAsync(
            ProjectApiClient.Delete($"/api/projects/{projectId}/members/{inactiveMember.Id}", inactiveEtag)))
        {
            Assert.Equal(HttpStatusCode.NoContent, deactivate.StatusCode);
        }

        await ReMintAsync(host, managerClient, manager);
        await ReMintAsync(host, activeClient, activeMember);
        await ReMintAsync(host, inactiveClient, inactiveMember);
        var managerVersion = await VersionAsync(manager.Id);
        var activeVersion = await VersionAsync(activeMember.Id);
        var inactiveVersion = await VersionAsync(inactiveMember.Id);
        var unrelatedVersion = await VersionAsync(unrelated.Id);

        using (var read = await managerClient.GetAsync($"/api/projects/{projectId}"))
        {
            Assert.Equal(HttpStatusCode.OK, read.StatusCode);
            var projectEtag = read.Headers.ETag?.Tag ?? throw new InvalidOperationException("Missing ETag.");
            using var deleted = await managerClient.SendAsync(
                ProjectApiClient.Delete($"/api/projects/{projectId}", projectEtag));
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }

        Assert.Equal(managerVersion + 1, await VersionAsync(manager.Id));
        Assert.Equal(activeVersion + 1, await VersionAsync(activeMember.Id));
        Assert.Equal(inactiveVersion, await VersionAsync(inactiveMember.Id));
        Assert.Equal(unrelatedVersion, await VersionAsync(unrelated.Id));

        using (var staleActive = await activeClient.GetAsync("/api/me"))
        {
            await AssertUnauthorizedAsync(staleActive);
        }

        using (var staleManager = await managerClient.GetAsync("/api/me"))
        {
            await AssertUnauthorizedAsync(staleManager);
        }

        using (var unaffectedInactive = await inactiveClient.GetAsync("/api/me"))
        {
            Assert.Equal(HttpStatusCode.OK, unaffectedInactive.StatusCode);
        }

        using (var unaffectedUnrelated = await unrelatedClient.GetAsync("/api/me"))
        {
            Assert.Equal(HttpStatusCode.OK, unaffectedUnrelated.StatusCode);
        }

        await ReMintAsync(host, activeClient, activeMember);
        using (var hidden = await activeClient.GetAsync($"/api/projects/{projectId}"))
        {
            Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        }
    }

    [Fact]
    public async Task Deactivating_the_last_eligible_superadmin_is_rejected_without_bumping_version()
    {
        using var host = RbacTestHost.Create(factory, new TestPrivilegedAssurance());
        await RemoveAllSuperAdminsAsync();
        var superAdmin = await RbacApi.CreateUserAsync(factory, RbacCatalog.SuperAdmin);
        var initialVersion = await VersionAsync(superAdmin.Id);

        using (var scope = host.Services.CreateScope())
        {
            var status = scope.ServiceProvider.GetRequiredService<IAccountStatusService>();
            var result = await status.SetActiveAsync(superAdmin.Id, false, CancellationToken.None);
            Assert.False(result.IsSuccess);
            Assert.Equal("rbac.last_superadmin", result.Error!.Code);
        }

        Assert.Equal(initialVersion, await VersionAsync(superAdmin.Id));
        using (var client = await MintedClientAsync(host, superAdmin))
        using (var stillValid = await client.GetAsync("/api/me"))
        {
            Assert.Equal(HttpStatusCode.OK, stillValid.StatusCode);
        }

        await RbacApi.CreateUserAsync(factory, RbacCatalog.SuperAdmin);
        using (var scope = host.Services.CreateScope())
        {
            var status = scope.ServiceProvider.GetRequiredService<IAccountStatusService>();
            Assert.True((await status.SetActiveAsync(superAdmin.Id, false, CancellationToken.None)).IsSuccess);
        }

        Assert.Equal(initialVersion + 1, await VersionAsync(superAdmin.Id));
    }
}
