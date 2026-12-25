using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using TaskFlow.API.Tests.Infrastructure;
using TaskFlow.Application.Rbac;
using TaskFlow.Domain.Projects;
using TaskFlow.Domain.Tasks;
using TaskFlow.Infrastructure.Identity;

namespace TaskFlow.API.Tests.Phase11;

/// <summary>
/// Phase 11 access-boundary coverage over HTTP + SQL: the union of global roles accumulates capabilities, a
/// local member without a global capability is stopped at the capability gate, a global capability without a
/// project relationship yields an empty list and hidden detail, and anonymous/unauthorized writes are refused
/// without a database change.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class Phase11AccessBoundaryApiTests(TaskFlowApiFactory factory)
{
    [Fact]
    public async Task Union_of_global_roles_accumulates_capabilities_over_http()
    {
        await using var scenario = await Phase11Scenario.CreateAsync(factory);
        var projectId = scenario.ProjectP1;

        // Viewer + Employee: the Employee ceiling contributes Tasks.Update, so the user can transition a task
        // assigned to them even though Viewer alone cannot write.
        var viewerEmployee = await TestUsers.CreateAsync(factory, RbacCatalog.Viewer, RbacCatalog.Employee);
        using var viewerEmployeeClient = await TestUsers.CreateMintedClientAsync(factory, viewerEmployee);
        await scenario.AddMemberAsync(scenario.ManagerClient, projectId, viewerEmployee.Id, RbacCatalog.Employee);
        await MintAsync(factory, viewerEmployeeClient, viewerEmployee);
        var ownTaskId = await scenario.SeedTaskAsync(
            projectId,
            "Union own task",
            scenario.Manager.Id,
            viewerEmployee.Id,
            DateTimeOffset.UtcNow);
        var ownEtag = await scenario.GetTaskEtagAsync(viewerEmployeeClient, projectId, ownTaskId);
        using (var transition = await viewerEmployeeClient.SendAsync(Phase11Scenario.PutJson(
            $"/api/projects/{projectId}/tasks/{ownTaskId}/status",
            new { status = "InProgress" },
            ownEtag)))
        {
            Assert.Equal(HttpStatusCode.NoContent, transition.StatusCode);
        }

        Assert.Equal(TaskItemStatus.InProgress, (await scenario.ReadTaskAsync(ownTaskId))!.Status);

        // Viewer + ProjectManager: the ProjectManager ceiling contributes Projects.Update, so the user can update
        // a project they manage.
        var viewerManager = await TestUsers.CreateAsync(factory, RbacCatalog.Viewer, RbacCatalog.ProjectManager);
        using var viewerManagerClient = await TestUsers.CreateMintedClientAsync(factory, viewerManager);
        var managedProject = await scenario.CreateProjectAsync(viewerManagerClient, "Union managed project");
        await MintAsync(factory, viewerManagerClient, viewerManager);
        var projectEtag = await scenario.GetProjectEtagAsync(viewerManagerClient, managedProject);
        using (var update = await viewerManagerClient.SendAsync(Phase11Scenario.PutJson(
            $"/api/projects/{managedProject}",
            new { name = "Union managed project renamed", description = (string?)null },
            projectEtag)))
        {
            Assert.Equal(HttpStatusCode.NoContent, update.StatusCode);
        }

        Assert.Equal("Union managed project renamed", (await scenario.ReadProjectAsync(managedProject))!.Name);

        // Viewer only: read works, writes are refused.
        var viewerOnly = await TestUsers.CreateAsync(factory, RbacCatalog.Viewer);
        using var viewerOnlyClient = await TestUsers.CreateMintedClientAsync(factory, viewerOnly);
        await scenario.AddMemberAsync(scenario.ManagerClient, projectId, viewerOnly.Id, RbacCatalog.Viewer);
        await MintAsync(factory, viewerOnlyClient, viewerOnly);
        Assert.Equal(HttpStatusCode.OK, (await viewerOnlyClient.GetAsync($"/api/projects/{projectId}")).StatusCode);
        using (var write = await viewerOnlyClient.PostAsJsonAsync(
            $"/api/projects/{projectId}/tasks",
            new { title = "Viewer write", description = (string?)null, assigneeId = (Guid?)null, dueAtUtc = (DateTimeOffset?)null }))
        {
            Assert.Equal(HttpStatusCode.Forbidden, write.StatusCode);
            Assert.Equal("auth.forbidden", (await RbacApi.JsonAsync(write)).GetProperty("code").GetString());
        }
    }

    [Fact]
    public async Task Local_member_without_global_capability_is_denied_by_the_capability_gate()
    {
        await using var scenario = await Phase11Scenario.CreateAsync(factory);
        var projectId = scenario.ProjectP1;

        // Positive DB evidence: the membership row exists and is active.
        var membership = await scenario.ReadMemberAsync(projectId, scenario.NoRole.Id);
        Assert.NotNull(membership);
        Assert.True(membership!.IsActive);

        // NoRole has no global role, so it lacks Projects.Read and is stopped at the capability gate.
        using (var list = await scenario.NoRoleClient.GetAsync("/api/projects"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, list.StatusCode);
            Assert.Equal("application/problem+json", list.Content.Headers.ContentType?.MediaType);
            Assert.Equal("auth.forbidden", (await RbacApi.JsonAsync(list)).GetProperty("code").GetString());
        }

        using (var detail = await scenario.NoRoleClient.GetAsync($"/api/projects/{projectId}"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, detail.StatusCode);
            Assert.Equal("auth.forbidden", (await RbacApi.JsonAsync(detail)).GetProperty("code").GetString());
        }
    }

    [Fact]
    public async Task Capability_without_membership_returns_empty_list_and_hidden_detail()
    {
        await using var scenario = await Phase11Scenario.CreateAsync(factory);

        // Viewer grants exactly Projects.Read + Tasks.Read, but the user has no project membership.
        var viewerNoMembership = await TestUsers.CreateAsync(factory, RbacCatalog.Viewer);
        using var client = await TestUsers.CreateMintedClientAsync(factory, viewerNoMembership);

        var list = await client.GetFromJsonAsync<JsonElement>("/api/projects?pageSize=100");
        Assert.Equal(0, list.GetProperty("totalCount").GetInt32());
        Assert.Empty(list.GetProperty("items").EnumerateArray());

        using (var projectDetail = await client.GetAsync($"/api/projects/{scenario.ProjectP1}"))
        {
            Assert.Equal(HttpStatusCode.NotFound, projectDetail.StatusCode);
            Assert.Equal("application/problem+json", projectDetail.Content.Headers.ContentType?.MediaType);
            Assert.Equal("project.not_found", (await RbacApi.JsonAsync(projectDetail)).GetProperty("code").GetString());
        }

        using (var taskDetail = await client.GetAsync(
            $"/api/projects/{scenario.ProjectP1}/tasks/{scenario.VisibleTask1}"))
        {
            Assert.Equal(HttpStatusCode.NotFound, taskDetail.StatusCode);
            Assert.Equal("application/problem+json", taskDetail.Content.Headers.ContentType?.MediaType);
            Assert.Equal("task.not_found", (await RbacApi.JsonAsync(taskDetail)).GetProperty("code").GetString());
        }
    }

    [Fact]
    public async Task Anonymous_requests_are_401_and_unauthorized_member_writes_are_403_without_db_change()
    {
        await using var scenario = await Phase11Scenario.CreateAsync(factory);
        var projectId = scenario.ProjectP1;

        // Anonymous callers cannot create, update or delete (complements RbacApiTests and ProjectsApiTests).
        using var anonymous = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync(
            "/api/projects",
            new { name = "Anonymous", description = (string?)null })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.SendAsync(Phase11Scenario.PutJson(
            $"/api/projects/{projectId}",
            new { name = "Anonymous", description = (string?)null },
            "\"AAAA\""))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.SendAsync(
            ProjectApiClient.Delete($"/api/projects/{projectId}", "\"AAAA\""))).StatusCode);

        // An active local Employee without Projects.Update is denied with 403 and the project is unchanged.
        // The manager CRUD lifecycle and resource-matrix denials are already covered by ProjectsApiTests and
        // ResourceAuthorizationNegativeApiTests; this adds the Phase 11 no-change evidence.
        var before = await scenario.ReadProjectAsync(projectId);
        Assert.NotNull(before);
        var etag = await scenario.GetProjectEtagAsync(scenario.ManagerClient, projectId);
        using (var denied = await scenario.EmployeeAClient.SendAsync(Phase11Scenario.PutJson(
            $"/api/projects/{projectId}",
            new { name = "Hacked", description = (string?)null },
            etag)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            Assert.Equal("application/problem+json", denied.Content.Headers.ContentType?.MediaType);
            Assert.Equal("auth.forbidden", (await RbacApi.JsonAsync(denied)).GetProperty("code").GetString());
        }

        var after = await scenario.ReadProjectAsync(projectId);
        Assert.NotNull(after);
        Assert.Equal(before!.Name, after!.Name);
        Assert.Equal(before.RowVersion, after.RowVersion);
    }

    [Fact]
    public async Task Inactive_membership_and_cross_project_leader_are_out_of_scope()
    {
        await using var scenario = await Phase11Scenario.CreateAsync(factory);

        // EmployeeB starts as an active member of P2 and can read it.
        Assert.Equal(
            HttpStatusCode.OK,
            (await scenario.EmployeeBClient.GetAsync($"/api/projects/{scenario.ProjectP2}")).StatusCode);

        // Manager deactivates EmployeeB on P2 through the API; the access version bumps, so re-mint a fresh token.
        await scenario.DeactivateMemberAsync(scenario.ManagerClient, scenario.ProjectP2, scenario.EmployeeB.Id);
        await scenario.RefreshAsync(scenario.EmployeeB);

        var membership = await scenario.ReadMemberAsync(scenario.ProjectP2, scenario.EmployeeB.Id);
        Assert.NotNull(membership);
        Assert.False(membership!.IsActive);

        // Project list no longer includes P2; detail and task list are hidden behind 404 project.not_found.
        var list = await scenario.EmployeeBClient.GetFromJsonAsync<JsonElement>("/api/projects?pageSize=100");
        Assert.Equal(0, list.GetProperty("totalCount").GetInt32());
        Assert.Empty(list.GetProperty("items").EnumerateArray());

        using (var detail = await scenario.EmployeeBClient.GetAsync($"/api/projects/{scenario.ProjectP2}"))
        {
            Assert.Equal(HttpStatusCode.NotFound, detail.StatusCode);
            Assert.Equal("application/problem+json", detail.Content.Headers.ContentType?.MediaType);
            Assert.Equal("project.not_found", (await RbacApi.JsonAsync(detail)).GetProperty("code").GetString());
        }

        using (var taskList = await scenario.EmployeeBClient.GetAsync($"/api/projects/{scenario.ProjectP2}/tasks"))
        {
            Assert.Equal(HttpStatusCode.NotFound, taskList.StatusCode);
            Assert.Equal("project.not_found", (await RbacApi.JsonAsync(taskList)).GetProperty("code").GetString());
        }

        // The inactive member lacks Members.Manage and is stopped at the capability gate (403 auth.forbidden).
        using (var members = await scenario.EmployeeBClient.GetAsync($"/api/projects/{scenario.ProjectP2}/members"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, members.StatusCode);
            Assert.Equal("auth.forbidden", (await RbacApi.JsonAsync(members)).GetProperty("code").GetString());
        }

        // Cross-project leader: Leader is a TeamLeader on P1 only, so P2 is hidden behind 404.
        using (var leaderP2 = await scenario.LeaderClient.GetAsync($"/api/projects/{scenario.ProjectP2}"))
        {
            Assert.Equal(HttpStatusCode.NotFound, leaderP2.StatusCode);
            Assert.Equal("project.not_found", (await RbacApi.JsonAsync(leaderP2)).GetProperty("code").GetString());
        }

        // P2OnlyMember is a member of P2 only, so P1 is hidden behind 404.
        using (var p2OnlyP1 = await scenario.P2OnlyMemberClient.GetAsync($"/api/projects/{scenario.ProjectP1}"))
        {
            Assert.Equal(HttpStatusCode.NotFound, p2OnlyP1.StatusCode);
            Assert.Equal("project.not_found", (await RbacApi.JsonAsync(p2OnlyP1)).GetProperty("code").GetString());
        }
    }

    [Fact]
    public async Task Global_project_manager_is_bounded_by_local_responsibility_and_membership()
    {
        await using var scenario = await Phase11Scenario.CreateAsync(factory);
        var projectId = scenario.ProjectP2;

        // A global ProjectManager holds Projects.Update/Delete, so the capability gate passes. Here they are
        // only a local Employee on P2, so the local responsibility is the ceiling and writes are refused.
        var globalManager = await TestUsers.CreateAsync(factory, RbacCatalog.ProjectManager);
        using var client = await TestUsers.CreateMintedClientAsync(factory, globalManager);
        await scenario.AddMemberAsync(scenario.ManagerClient, projectId, globalManager.Id, RbacCatalog.Employee);
        await MintAsync(factory, client, globalManager);

        var before = await scenario.ReadProjectAsync(projectId);
        Assert.NotNull(before);
        var etag = await scenario.GetProjectEtagAsync(client, projectId);

        using (var update = await client.SendAsync(Phase11Scenario.PutJson(
            $"/api/projects/{projectId}",
            new { name = "Cross-project rename", description = (string?)null },
            etag)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, update.StatusCode);
            Assert.Equal("application/problem+json", update.Content.Headers.ContentType?.MediaType);
            Assert.Equal("resource.forbidden", (await RbacApi.JsonAsync(update)).GetProperty("code").GetString());
        }

        using (var delete = await client.SendAsync(ProjectApiClient.Delete($"/api/projects/{projectId}", etag)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, delete.StatusCode);
            Assert.Equal("application/problem+json", delete.Content.Headers.ContentType?.MediaType);
            Assert.Equal("resource.forbidden", (await RbacApi.JsonAsync(delete)).GetProperty("code").GetString());
        }

        // DB unchanged: the project still exists with its original name and row version.
        var after = await scenario.ReadProjectAsync(projectId);
        Assert.NotNull(after);
        Assert.Equal(before!.Name, after!.Name);
        Assert.Equal(before.RowVersion, after.RowVersion);
        Assert.True(await scenario.ProjectExistsAsync(projectId));

        // The same global ProjectManager with no membership at all cannot see P3: writes are hidden behind 404.
        using (var nonMemberUpdate = await client.SendAsync(Phase11Scenario.PutJson(
            $"/api/projects/{scenario.ProjectP3}",
            new { name = "Hidden rename", description = (string?)null },
            "\"AAAA\"")))
        {
            Assert.Equal(HttpStatusCode.NotFound, nonMemberUpdate.StatusCode);
            Assert.Equal("application/problem+json", nonMemberUpdate.Content.Headers.ContentType?.MediaType);
            Assert.Equal("project.not_found", (await RbacApi.JsonAsync(nonMemberUpdate)).GetProperty("code").GetString());
        }

        using (var nonMemberDelete = await client.SendAsync(
            ProjectApiClient.Delete($"/api/projects/{scenario.ProjectP3}", "\"AAAA\"")))
        {
            Assert.Equal(HttpStatusCode.NotFound, nonMemberDelete.StatusCode);
            Assert.Equal("application/problem+json", nonMemberDelete.Content.Headers.ContentType?.MediaType);
            Assert.Equal("project.not_found", (await RbacApi.JsonAsync(nonMemberDelete)).GetProperty("code").GetString());
        }

        Assert.True(await scenario.ProjectExistsAsync(scenario.ProjectP3));
    }

    [Fact]
    public async Task Local_responsibility_is_a_hard_ceiling_even_with_global_management_capabilities()
    {
        await using var scenario = await Phase11Scenario.CreateAsync(factory);
        var projectId = scenario.ProjectP1;

        // A global ProjectManager (Projects.Update, Projects.Delete, Members.Manage) who is only a local
        // Viewer on P1. The capability gate passes, so any denial must come from the local responsibility.
        var globalManager = await TestUsers.CreateAsync(factory, RbacCatalog.ProjectManager);
        using var client = await TestUsers.CreateMintedClientAsync(factory, globalManager);
        await scenario.AddMemberAsync(scenario.ManagerClient, projectId, globalManager.Id, RbacCatalog.Viewer);
        await MintAsync(factory, client, globalManager);

        var membership = await scenario.ReadMemberAsync(projectId, globalManager.Id);
        Assert.NotNull(membership);
        Assert.True(membership!.IsActive);
        Assert.Equal(ProjectResponsibility.Viewer, membership.Responsibility);

        // Member list: global Members.Manage clears the policy, local Viewer is refused by resource access.
        using (var members = await client.GetAsync($"/api/projects/{projectId}/members?pageSize=100"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, members.StatusCode);
            Assert.Equal("application/problem+json", members.Content.Headers.ContentType?.MediaType);
            Assert.Equal("resource.forbidden", (await RbacApi.JsonAsync(members)).GetProperty("code").GetString());
        }

        var before = await scenario.ReadProjectAsync(projectId);
        Assert.NotNull(before);
        var membersBefore = await scenario.CountMembersAsync(projectId);
        var tasksBefore = await scenario.CountTasksAsync(projectId);
        var etag = await scenario.GetProjectEtagAsync(client, projectId);

        using (var update = await client.SendAsync(Phase11Scenario.PutJson(
            $"/api/projects/{projectId}",
            new { name = "Viewer ceiling rename", description = (string?)null },
            etag)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, update.StatusCode);
            Assert.Equal("application/problem+json", update.Content.Headers.ContentType?.MediaType);
            Assert.Equal("resource.forbidden", (await RbacApi.JsonAsync(update)).GetProperty("code").GetString());
        }

        using (var delete = await client.SendAsync(ProjectApiClient.Delete($"/api/projects/{projectId}", etag)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, delete.StatusCode);
            Assert.Equal("application/problem+json", delete.Content.Headers.ContentType?.MediaType);
            Assert.Equal("resource.forbidden", (await RbacApi.JsonAsync(delete)).GetProperty("code").GetString());
        }

        // DB unchanged: project intact, same row version, no membership or task removed.
        var after = await scenario.ReadProjectAsync(projectId);
        Assert.NotNull(after);
        Assert.Equal(before!.Name, after!.Name);
        Assert.Equal(before.RowVersion, after.RowVersion);
        Assert.True(await scenario.ProjectExistsAsync(projectId));
        Assert.Equal(membersBefore, await scenario.CountMembersAsync(projectId));
        Assert.Equal(tasksBefore, await scenario.CountTasksAsync(projectId));
    }

    private static async Task MintAsync(TaskFlowApiFactory factory, HttpClient client, ApplicationUser user)
    {
        var accessVersion = await TestUsers.GetAccessVersionAsync(factory, user.Id);
        var sessionId = await TestUsers.CreateSessionAsync(factory, user.Id, accessVersion);
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", JwtTestTokens.CreateValid(user.Id, accessVersion, sessionId));
    }
}
