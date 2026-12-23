using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow.API.Tests.Infrastructure;
using TaskFlow.Application.Rbac;
using TaskFlow.Domain.Tasks;

namespace TaskFlow.API.Tests;

[Collection(SqlCollection.Name)]
public sealed class ResourceAuthorizationNegativeApiTests(TaskFlowApiFactory factory)
{
    [Fact]
    public async Task Local_viewer_cannot_write_even_with_direct_write_grants()
    {
        await using var rbac = await RbacScope.CreateAsync(factory);
        await using var scenario = await ResourceScenario.CreateAsync(factory);

        await scenario.GrantAsync(scenario.Viewer.Id, PermissionCodes.TasksUpdate);
        await scenario.GrantAsync(scenario.Viewer.Id, PermissionCodes.TasksCreate);
        await scenario.GrantAsync(scenario.Viewer.Id, PermissionCodes.TasksAssign);
        await scenario.GrantAsync(scenario.Viewer.Id, PermissionCodes.ProjectsUpdate);
        await scenario.RefreshAsync(scenario.Viewer);

        // The grants are effective globally: the viewer's live permissions now include the write codes.
        var permissions = await RbacApi.CurrentPermissionsAsync(scenario.ViewerClient);
        Assert.Contains(PermissionCodes.TasksUpdate, permissions);
        Assert.Contains(PermissionCodes.ProjectsUpdate, permissions);

        // The local Viewer ceiling still denies every write.
        var projectEtag = await GetProjectEtagAsync(scenario.ViewerClient, scenario.ProjectP);
        using (var updateProject = await scenario.ViewerClient.SendAsync(ResourceScenario.PutJson(
            $"/api/projects/{scenario.ProjectP}",
            new { name = "Hacked", description = (string?)null },
            projectEtag)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, updateProject.StatusCode);
        }

        var taskEtag = await scenario.GetTaskEtagAsync(scenario.ViewerClient, scenario.ProjectP, scenario.TaskA);
        using (var changeStatus = await scenario.ViewerClient.SendAsync(ResourceScenario.PutJson(
            $"/api/projects/{scenario.ProjectP}/tasks/{scenario.TaskA}/status",
            new { status = "InProgress" },
            taskEtag)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, changeStatus.StatusCode);
        }

        using (var updateTask = await scenario.ViewerClient.SendAsync(ResourceScenario.PutJson(
            $"/api/projects/{scenario.ProjectP}/tasks/{scenario.TaskA}",
            new { title = "Hacked", description = (string?)null, dueAtUtc = (DateTimeOffset?)null },
            taskEtag)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, updateTask.StatusCode);
        }

        using (var createTask = await scenario.ViewerClient.PostAsJsonAsync(
            $"/api/projects/{scenario.ProjectP}/tasks",
            new { title = "Hacked", description = (string?)null, assigneeId = (Guid?)null, dueAtUtc = (DateTimeOffset?)null }))
        {
            Assert.Equal(HttpStatusCode.Forbidden, createTask.StatusCode);
        }

        var project = await ReadProjectNameAsync(scenario.ProjectP);
        Assert.Equal("Project P", project);
        Assert.Equal(TaskItemStatus.Todo, (await scenario.ReadTaskAsync(scenario.TaskA))!.Status);
        Assert.Equal("Task A", (await scenario.ReadTaskAsync(scenario.TaskA))!.Title);
        Assert.Equal(6, await scenario.CountTasksAsync(scenario.ProjectP));
    }

    [Fact]
    public async Task Admin_without_project_membership_gets_uniform_404_even_with_business_grants()
    {
        await using var rbac = await RbacScope.CreateAsync(factory);
        await using var scenario = await ResourceScenario.CreateAsync(factory);

        await scenario.GrantAsync(scenario.Admin.Id, PermissionCodes.ProjectsRead);
        await scenario.GrantAsync(scenario.Admin.Id, PermissionCodes.ProjectsUpdate);
        await scenario.GrantAsync(scenario.Admin.Id, PermissionCodes.TasksRead);
        await scenario.GrantAsync(scenario.Admin.Id, PermissionCodes.TasksUpdate);
        await scenario.RefreshAsync(scenario.Admin);

        // The admin has the global capabilities, so the project list succeeds but is empty (no memberships).
        var list = await scenario.AdminClient.GetFromJsonAsync<JsonElement>("/api/projects?pageSize=100");
        Assert.Equal(0, list.GetProperty("totalCount").GetInt32());

        Assert.Equal(HttpStatusCode.NotFound, (await scenario.AdminClient.GetAsync(
            $"/api/projects/{scenario.ProjectP}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await scenario.AdminClient.GetAsync(
            $"/api/projects/{scenario.ProjectP}/tasks")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await scenario.AdminClient.GetAsync(
            $"/api/projects/{scenario.ProjectP}/tasks/{scenario.TaskA}")).StatusCode);

        var projectEtag = await GetProjectEtagAsync(scenario.ManagerClient, scenario.ProjectP);
        using (var update = await scenario.AdminClient.SendAsync(ResourceScenario.PutJson(
            $"/api/projects/{scenario.ProjectP}",
            new { name = "Hacked", description = (string?)null },
            projectEtag)))
        {
            Assert.Equal(HttpStatusCode.NotFound, update.StatusCode);
        }

        Assert.Equal("Project P", await ReadProjectNameAsync(scenario.ProjectP));
    }

    [Fact]
    public async Task Employee_cannot_edit_task_title_and_cannot_assign_implicitly()
    {
        await using var scenario = await ResourceScenario.CreateAsync(factory);

        var etagA = await scenario.GetTaskEtagAsync(scenario.EmployeeAClient, scenario.ProjectP, scenario.TaskA);

        // Editing title/details is outside the Employee matrix even with Tasks.Update.
        using (var update = await scenario.EmployeeAClient.SendAsync(ResourceScenario.PutJson(
            $"/api/projects/{scenario.ProjectP}/tasks/{scenario.TaskA}",
            new { title = "Hacked", description = (string?)null, assigneeId = scenario.EmployeeB.Id },
            etagA)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, update.StatusCode);
        }

        var afterEdit = await scenario.ReadTaskAsync(scenario.TaskA);
        Assert.Equal("Task A", afterEdit!.Title);
        Assert.Equal(scenario.EmployeeA.Id, afterEdit.AssigneeId);

        // Extra assigneeId in the status body is ignored: no implicit assignment.
        using (var status = await scenario.EmployeeAClient.SendAsync(ResourceScenario.PutJson(
            $"/api/projects/{scenario.ProjectP}/tasks/{scenario.TaskA}/status",
            new { status = "InProgress", assigneeId = scenario.EmployeeB.Id },
            etagA)))
        {
            Assert.Equal(HttpStatusCode.NoContent, status.StatusCode);
        }

        var afterStatus = await scenario.ReadTaskAsync(scenario.TaskA);
        Assert.Equal(TaskItemStatus.InProgress, afterStatus!.Status);
        Assert.Equal(scenario.EmployeeA.Id, afterStatus.AssigneeId);

        // The manager's detail update also ignores assigneeId; assignment goes through the dedicated endpoint.
        var managerEtag = await scenario.GetTaskEtagAsync(scenario.ManagerClient, scenario.ProjectP, scenario.TaskA);
        using (var managerUpdate = await scenario.ManagerClient.SendAsync(ResourceScenario.PutJson(
            $"/api/projects/{scenario.ProjectP}/tasks/{scenario.TaskA}",
            new { title = "Task A renamed", description = (string?)null, assigneeId = scenario.EmployeeB.Id },
            managerEtag)))
        {
            Assert.Equal(HttpStatusCode.NoContent, managerUpdate.StatusCode);
        }

        var afterManagerUpdate = await scenario.ReadTaskAsync(scenario.TaskA);
        Assert.Equal("Task A renamed", afterManagerUpdate!.Title);
        Assert.Equal(scenario.EmployeeA.Id, afterManagerUpdate.AssigneeId);
    }

    [Fact]
    public async Task Assign_and_create_reject_inactive_or_non_member_assignees()
    {
        await using var scenario = await ResourceScenario.CreateAsync(factory);

        var taskEtag = await scenario.GetTaskEtagAsync(
            scenario.ManagerClient,
            scenario.ProjectP,
            scenario.TaskUnassigned);

        using (var inactive = await scenario.ManagerClient.SendAsync(ResourceScenario.PutJson(
            $"/api/projects/{scenario.ProjectP}/tasks/{scenario.TaskUnassigned}/assignee",
            new { assigneeId = scenario.InactiveMember.Id },
            taskEtag)))
        {
            Assert.Equal(HttpStatusCode.Conflict, inactive.StatusCode);
            Assert.Equal("task.assignee.inactive", (await RbacApi.JsonAsync(inactive)).GetProperty("code").GetString());
        }

        using (var nonMember = await scenario.ManagerClient.SendAsync(ResourceScenario.PutJson(
            $"/api/projects/{scenario.ProjectP}/tasks/{scenario.TaskUnassigned}/assignee",
            new { assigneeId = scenario.NonMember.Id },
            taskEtag)))
        {
            Assert.Equal(HttpStatusCode.BadRequest, nonMember.StatusCode);
            Assert.Equal("task.assignee.not_member", (await RbacApi.JsonAsync(nonMember)).GetProperty("code").GetString());
        }

        Assert.Null((await scenario.ReadTaskAsync(scenario.TaskUnassigned))!.AssigneeId);

        using (var createInactive = await scenario.ManagerClient.PostAsJsonAsync(
            $"/api/projects/{scenario.ProjectP}/tasks",
            new { title = "Bad assignee", description = (string?)null, assigneeId = scenario.InactiveMember.Id, dueAtUtc = (DateTimeOffset?)null }))
        {
            Assert.Equal(HttpStatusCode.Conflict, createInactive.StatusCode);
        }

        using (var createNonMember = await scenario.ManagerClient.PostAsJsonAsync(
            $"/api/projects/{scenario.ProjectP}/tasks",
            new { title = "Bad assignee", description = (string?)null, assigneeId = scenario.NonMember.Id, dueAtUtc = (DateTimeOffset?)null }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, createNonMember.StatusCode);
        }

        Assert.Equal(6, await scenario.CountTasksAsync(scenario.ProjectP));

        // A valid active member can be assigned.
        using (var valid = await scenario.ManagerClient.SendAsync(ResourceScenario.PutJson(
            $"/api/projects/{scenario.ProjectP}/tasks/{scenario.TaskUnassigned}/assignee",
            new { assigneeId = scenario.EmployeeA.Id },
            taskEtag)))
        {
            Assert.Equal(HttpStatusCode.NoContent, valid.StatusCode);
        }

        Assert.Equal(scenario.EmployeeA.Id, (await scenario.ReadTaskAsync(scenario.TaskUnassigned))!.AssigneeId);
    }

    [Fact]
    public async Task Member_management_guards_self_change_and_open_tasks_and_deactivation_invalidates_the_old_jwt()
    {
        await using var scenario = await ResourceScenario.CreateAsync(factory);

        // Non-managers cannot manage members (global Members.Manage is missing from their ceiling).
        Assert.Equal(HttpStatusCode.Forbidden, (await scenario.LeaderClient.GetAsync(
            $"/api/projects/{scenario.ProjectP}/members")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await scenario.EmployeeAClient.GetAsync(
            $"/api/projects/{scenario.ProjectP}/members")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await scenario.ManagerClient.GetAsync(
            $"/api/projects/{scenario.ProjectP}/members")).StatusCode);

        // Self role change and self deactivation are forbidden.
        var managerEtag = await scenario.GetMemberEtagAsync(scenario.ManagerClient, scenario.ProjectP, scenario.Manager.Id);
        using (var selfRole = await scenario.ManagerClient.SendAsync(ResourceScenario.PutJson(
            $"/api/projects/{scenario.ProjectP}/members/{scenario.Manager.Id}/role",
            new { responsibility = "Viewer" },
            managerEtag)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, selfRole.StatusCode);
            Assert.Equal("member.self_change", (await RbacApi.JsonAsync(selfRole)).GetProperty("code").GetString());
        }

        using (var selfDeactivate = await scenario.ManagerClient.SendAsync(
            ProjectApiClient.Delete($"/api/projects/{scenario.ProjectP}/members/{scenario.Manager.Id}", managerEtag)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, selfDeactivate.StatusCode);
        }

        // Deactivating a member with an open task is a conflict.
        var memberBEtag = await scenario.GetMemberEtagAsync(scenario.ManagerClient, scenario.ProjectP, scenario.EmployeeB.Id);
        using (var hasOpenTasks = await scenario.ManagerClient.SendAsync(
            ProjectApiClient.Delete($"/api/projects/{scenario.ProjectP}/members/{scenario.EmployeeB.Id}", memberBEtag)))
        {
            Assert.Equal(HttpStatusCode.Conflict, hasOpenTasks.StatusCode);
            Assert.Equal("member.has_open_tasks", (await RbacApi.JsonAsync(hasOpenTasks)).GetProperty("code").GetString());
        }

        // Unassign every open task first (TaskB and the task created by A but assigned to B), then deactivate.
        foreach (var openTask in new[] { scenario.TaskB, scenario.TaskCreatedByAAssignedToB })
        {
            var openTaskEtag = await scenario.GetTaskEtagAsync(scenario.ManagerClient, scenario.ProjectP, openTask);
            using var unassign = await scenario.ManagerClient.SendAsync(ResourceScenario.PutJson(
                $"/api/projects/{scenario.ProjectP}/tasks/{openTask}/assignee",
                new { assigneeId = (Guid?)null },
                openTaskEtag));
            Assert.Equal(HttpStatusCode.NoContent, unassign.StatusCode);
        }

        memberBEtag = await scenario.GetMemberEtagAsync(scenario.ManagerClient, scenario.ProjectP, scenario.EmployeeB.Id);
        using (var deactivate = await scenario.ManagerClient.SendAsync(
            ProjectApiClient.Delete($"/api/projects/{scenario.ProjectP}/members/{scenario.EmployeeB.Id}", memberBEtag)))
        {
            Assert.Equal(HttpStatusCode.NoContent, deactivate.StatusCode);
        }

        Assert.False((await scenario.ReadMemberAsync(scenario.ProjectP, scenario.EmployeeB.Id))!.IsActive);

        // Phase 08: deactivation bumps EmployeeB's access version, so the old JWT is rejected everywhere.
        await AssertUnauthorizedAsync(await scenario.EmployeeBClient.GetAsync("/api/me"));
        await AssertUnauthorizedAsync(await scenario.EmployeeBClient.GetAsync(
            $"/api/projects/{scenario.ProjectP}"));
        await AssertUnauthorizedAsync(await scenario.EmployeeBClient.GetAsync(
            $"/api/projects/{scenario.ProjectP}/tasks/{scenario.TaskB}"));
        await AssertUnauthorizedAsync(await scenario.EmployeeBClient.GetAsync(
            $"/api/projects/{scenario.ProjectP}/tasks"));

        // A fresh token authenticates, but the deactivated membership is now outside the actor's view.
        await scenario.RefreshAsync(scenario.EmployeeB);
        Assert.Equal(HttpStatusCode.OK, (await scenario.EmployeeBClient.GetAsync("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await scenario.EmployeeBClient.GetAsync(
            $"/api/projects/{scenario.ProjectP}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await scenario.EmployeeBClient.GetAsync(
            $"/api/projects/{scenario.ProjectP}/tasks/{scenario.TaskB}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await scenario.EmployeeBClient.GetAsync(
            $"/api/projects/{scenario.ProjectP}/tasks")).StatusCode);
    }

    [Fact]
    public async Task Reopen_requires_local_manager_or_leader_and_a_reason_and_clears_an_inactive_assignee()
    {
        await using var scenario = await ResourceScenario.CreateAsync(factory);

        var doneEtag = await scenario.GetTaskEtagAsync(scenario.ManagerClient, scenario.ProjectP, scenario.TaskDone);

        // An employee cannot reopen even though Tasks.Update is in the Employee ceiling.
        using (var employeeReopen = await scenario.EmployeeBClient.SendAsync(ResourceScenario.PostJson(
            $"/api/projects/{scenario.ProjectP}/tasks/{scenario.TaskDone}/reopen",
            new { reason = "Try to reopen" },
            doneEtag)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, employeeReopen.StatusCode);
        }

        // A leader must supply a reason.
        using (var noReason = await scenario.LeaderClient.SendAsync(ResourceScenario.PostJson(
            $"/api/projects/{scenario.ProjectP}/tasks/{scenario.TaskDone}/reopen",
            new { reason = "   " },
            doneEtag)))
        {
            Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);
            Assert.Equal("task.reopen.reason_required", (await RbacApi.JsonAsync(noReason)).GetProperty("code").GetString());
        }

        using (var reopen = await scenario.LeaderClient.SendAsync(ResourceScenario.PostJson(
            $"/api/projects/{scenario.ProjectP}/tasks/{scenario.TaskDone}/reopen",
            new { reason = "Regression found" },
            doneEtag)))
        {
            Assert.Equal(HttpStatusCode.NoContent, reopen.StatusCode);
        }

        var reopened = await scenario.ReadTaskAsync(scenario.TaskDone);
        Assert.Equal(TaskItemStatus.Todo, reopened!.Status);

        // Reopening a task whose assignee has since been deactivated clears the assignee.
        var temp = await TestUsers.CreateAsync(factory, RbacCatalog.Employee);
        await scenario.AddMemberAsync(scenario.ManagerClient, scenario.ProjectP, temp.Id, RbacCatalog.Employee);
        var tempTask = await scenario.CreateTaskAsync(scenario.ManagerClient, scenario.ProjectP, "Reopen me", temp.Id);
        await scenario.TransitionAsync(scenario.ManagerClient, scenario.ProjectP, tempTask, "InProgress");
        await scenario.TransitionAsync(scenario.ManagerClient, scenario.ProjectP, tempTask, "Done");

        var tempMemberEtag = await scenario.GetMemberEtagAsync(scenario.ManagerClient, scenario.ProjectP, temp.Id);
        using (var deactivate = await scenario.ManagerClient.SendAsync(
            ProjectApiClient.Delete($"/api/projects/{scenario.ProjectP}/members/{temp.Id}", tempMemberEtag)))
        {
            Assert.Equal(HttpStatusCode.NoContent, deactivate.StatusCode);
        }

        var tempTaskEtag = await scenario.GetTaskEtagAsync(scenario.LeaderClient, scenario.ProjectP, tempTask);
        using (var reopenTemp = await scenario.LeaderClient.SendAsync(ResourceScenario.PostJson(
            $"/api/projects/{scenario.ProjectP}/tasks/{tempTask}/reopen",
            new { reason = "Needs follow-up" },
            tempTaskEtag)))
        {
            Assert.Equal(HttpStatusCode.NoContent, reopenTemp.StatusCode);
        }

        var reopenedTemp = await scenario.ReadTaskAsync(tempTask);
        Assert.Equal(TaskItemStatus.Todo, reopenedTemp!.Status);
        Assert.Null(reopenedTemp.AssigneeId);
    }

    [Fact]
    public async Task Project_delete_is_blocked_by_real_task_dependency_and_an_empty_project_is_deletable()
    {
        await using var scenario = await ResourceScenario.CreateAsync(factory);

        var projectEtag = await GetProjectEtagAsync(scenario.ManagerClient, scenario.ProjectP);
        using (var blocked = await scenario.ManagerClient.SendAsync(
            ProjectApiClient.Delete($"/api/projects/{scenario.ProjectP}", projectEtag)))
        {
            Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
            Assert.Equal("project.has_tasks", (await RbacApi.JsonAsync(blocked)).GetProperty("code").GetString());
        }

        Assert.True(await scenario.ProjectExistsAsync(scenario.ProjectP));

        // A fresh project with only the creator membership has no business dependency and can be deleted.
        var emptyProject = await scenario.CreateProjectAsync(scenario.ManagerClient, "Empty project");
        await scenario.RefreshAsync(scenario.Manager);
        var emptyEtag = await GetProjectEtagAsync(scenario.ManagerClient, emptyProject);
        using (var deleted = await scenario.ManagerClient.SendAsync(
            ProjectApiClient.Delete($"/api/projects/{emptyProject}", emptyEtag)))
        {
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }

        Assert.False(await scenario.ProjectExistsAsync(emptyProject));
        // Phase 08: deleting the project deactivates the creator's membership and bumps the access
        // version, so the manager's previous JWT is rejected immediately.
        await AssertUnauthorizedAsync(await scenario.ManagerClient.GetAsync("/api/me"));
        await scenario.RefreshAsync(scenario.Manager);
        Assert.Equal(HttpStatusCode.NotFound, (await scenario.ManagerClient.GetAsync(
            $"/api/projects/{emptyProject}")).StatusCode);
    }

    [Fact]
    public async Task Project_creation_is_atomic_with_creator_membership_and_grants_no_read_capability()
    {
        await using var rbac = await RbacScope.CreateAsync(factory);
        var creator = await TestUsers.CreateAsync(factory);
        await GrantAsync(creator.Id, PermissionCodes.ProjectsCreate);
        using var creatorClient = await TestUsers.CreateClientForUserAsync(factory, creator);

        using var created = await creatorClient.PostAsJsonAsync(
            "/api/projects",
            new { name = "Created by grant", description = (string?)null });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var projectId = (await RbacApi.JsonAsync(created)).GetProperty("id").GetGuid();

        // The creator is an active local ProjectManager in the same unit of work.
        var membership = await ReadMemberAsync(projectId, creator.Id);
        Assert.NotNull(membership);
        Assert.True(membership!.IsActive);
        Assert.Equal(TaskFlow.Domain.Projects.ProjectResponsibility.ProjectManager, membership.Responsibility);

        // Phase 08: project creation bumps the creator's access version, so the old JWT is rejected.
        await AssertUnauthorizedAsync(await creatorClient.GetAsync("/api/me"));
        await AssertUnauthorizedAsync(await creatorClient.GetAsync($"/api/projects/{projectId}"));

        // After refreshing the token, the membership still grants no global capability: without
        // Projects.Read the Location is 403.
        await RefreshTokenAsync(creatorClient, creator.Id);
        Assert.Equal(HttpStatusCode.Forbidden, (await creatorClient.GetAsync($"/api/projects/{projectId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await creatorClient.GetAsync("/api/projects")).StatusCode);
    }

    private async Task RefreshTokenAsync(HttpClient client, Guid userId)
    {
        var accessVersion = await TestUsers.GetAccessVersionAsync(factory, userId);
        var sessionId = await TestUsers.CreateSessionAsync(factory, userId, accessVersion);
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", JwtTestTokens.CreateValid(userId, accessVersion, sessionId));
    }

    private static async Task AssertUnauthorizedAsync(HttpResponseMessage response)
    {
        using (response)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
            Assert.Contains(
                response.Headers.WwwAuthenticate,
                header => string.Equals(header.Scheme, "Bearer", StringComparison.OrdinalIgnoreCase));
            Assert.Equal("auth.unauthorized", (await RbacApi.JsonAsync(response)).GetProperty("code").GetString());
        }
    }

    private async Task GrantAsync(Guid userId, string permissionCode)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlow.Infrastructure.Persistence.TaskFlowDbContext>();
        var now = DateTimeOffset.UtcNow;
        db.UserPermissions.Add(TaskFlow.Domain.Rbac.UserPermission.Create(
            Guid.NewGuid(),
            userId,
            RbacApi.PermissionId(permissionCode),
            Guid.NewGuid(),
            "Phase 07 test grant",
            now.AddMinutes(-5),
            now.AddHours(1)));
        await db.SaveChangesAsync();
    }

    private async Task<MemberSnapshot?> ReadMemberAsync(Guid projectId, Guid userId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlow.Infrastructure.Persistence.TaskFlowDbContext>();
        return await db.ProjectMembers.AsNoTracking()
            .Where(member => member.ProjectId == projectId && member.UserId == userId)
            .Select(member => new MemberSnapshot(member.Responsibility, member.IsActive, member.RowVersion))
            .SingleOrDefaultAsync();
    }

    private async Task<string?> ReadProjectNameAsync(Guid projectId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlow.Infrastructure.Persistence.TaskFlowDbContext>();
        return await db.Projects
            .Where(project => project.Id == projectId)
            .Select(project => project.Name.Value)
            .SingleOrDefaultAsync();
    }

    private static async Task<string> GetProjectEtagAsync(HttpClient client, Guid projectId)
    {
        using var response = await client.GetAsync($"/api/projects/{projectId}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return response.Headers.ETag?.Tag ?? throw new InvalidOperationException("Missing ETag.");
    }
}
