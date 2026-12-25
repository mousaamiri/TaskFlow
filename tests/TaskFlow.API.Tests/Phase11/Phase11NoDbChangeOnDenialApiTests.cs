using System.Net;
using System.Net.Http.Json;
using TaskFlow.API.Tests.Infrastructure;
using TaskFlow.Application.Audit;
using TaskFlow.Application.Rbac;
using TaskFlow.Domain.Tasks;

namespace TaskFlow.API.Tests.Phase11;

/// <summary>
/// Phase 11 acceptance criterion 2 (HTTP + SQL): a denied request must not mutate the database. Each denial is
/// driven with a valid payload, a fresh ETag, an active account and a live session; the target row and relevant
/// counts are snapshotted before with one scope and re-read after with a brand-new scope plus AsNoTracking. A
/// matching successful request proves the operation is otherwise possible.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class Phase11NoDbChangeOnDenialApiTests(TaskFlowApiFactory factory)
{
    [Fact]
    public async Task Denied_task_create_leaves_task_count_unchanged_and_manager_create_succeeds()
    {
        await using var scenario = await Phase11Scenario.CreateAsync(factory);
        var projectId = scenario.ProjectP1;
        var before = await scenario.CountTasksAsync(projectId);

        // EmployeeA lacks the global Tasks.Create capability, so the policy gate refuses before any write.
        using (var denied = await scenario.EmployeeAClient.PostAsJsonAsync(
            $"/api/projects/{projectId}/tasks",
            new { title = "Denied create", description = (string?)null, assigneeId = (Guid?)null, dueAtUtc = (DateTimeOffset?)null }))
        {
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            Assert.Equal("application/problem+json", denied.Content.Headers.ContentType?.MediaType);
            Assert.Equal("auth.forbidden", (await RbacApi.JsonAsync(denied)).GetProperty("code").GetString());
        }

        Assert.Equal(before, await scenario.CountTasksAsync(projectId));

        // Matching success: the manager has Tasks.Create and an active local ProjectManager membership.
        using var created = await scenario.ManagerClient.PostAsJsonAsync(
            $"/api/projects/{projectId}/tasks",
            new { title = "Manager create", description = (string?)null, assigneeId = (Guid?)null, dueAtUtc = (DateTimeOffset?)null });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(before + 1, await scenario.CountTasksAsync(projectId));
    }

    [Fact]
    public async Task Denied_task_details_update_leaves_task_unchanged_and_manager_update_succeeds()
    {
        await using var scenario = await Phase11Scenario.CreateAsync(factory);
        var projectId = scenario.ProjectP1;
        var colleagueTask = scenario.HiddenTaskAssigned1;
        var before = await scenario.ReadTaskAsync(colleagueTask);
        Assert.NotNull(before);

        // EmployeeA has Tasks.Update but the colleague's task is outside their relationship scope; the manager
        // supplies a fresh ETag so the denial is the relationship rule, not a precondition failure.
        var etag = await scenario.GetTaskEtagAsync(scenario.ManagerClient, projectId, colleagueTask);
        using (var denied = await scenario.EmployeeAClient.SendAsync(Phase11Scenario.PutJson(
            $"/api/projects/{projectId}/tasks/{colleagueTask}",
            new { title = "Hacked", description = "Hacked", dueAtUtc = (DateTimeOffset?)null },
            etag)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            Assert.Equal("application/problem+json", denied.Content.Headers.ContentType?.MediaType);
            Assert.Equal("resource.forbidden", (await RbacApi.JsonAsync(denied)).GetProperty("code").GetString());
        }

        var after = await scenario.ReadTaskAsync(colleagueTask);
        Assert.NotNull(after);
        Assert.Equal(before!.Title, after!.Title);
        Assert.Equal(before.Description, after.Description);
        Assert.Equal(before.Status, after.Status);
        Assert.Equal(before.AssigneeId, after.AssigneeId);
        Assert.Equal(before.CreatedBy, after.CreatedBy);
        Assert.Equal(before.RowVersion, after.RowVersion);

        // Matching success: the manager updates the same task with the still-valid ETag.
        using var managerUpdate = await scenario.ManagerClient.SendAsync(Phase11Scenario.PutJson(
            $"/api/projects/{projectId}/tasks/{colleagueTask}",
            new { title = "Colleague task renamed", description = "Updated", dueAtUtc = (DateTimeOffset?)null },
            etag));
        Assert.Equal(HttpStatusCode.NoContent, managerUpdate.StatusCode);
        Assert.Equal("Colleague task renamed", (await scenario.ReadTaskAsync(colleagueTask))!.Title);
    }

    [Fact]
    public async Task Denied_task_status_transition_leaves_task_unchanged_and_own_transition_succeeds()
    {
        await using var scenario = await Phase11Scenario.CreateAsync(factory);
        var projectId = scenario.ProjectP1;
        var colleagueTask = scenario.HiddenTaskAssigned1;
        var before = await scenario.ReadTaskAsync(colleagueTask);
        Assert.NotNull(before);

        var colleagueEtag = await scenario.GetTaskEtagAsync(scenario.ManagerClient, projectId, colleagueTask);
        using (var denied = await scenario.EmployeeAClient.SendAsync(Phase11Scenario.PutJson(
            $"/api/projects/{projectId}/tasks/{colleagueTask}/status",
            new { status = "InProgress" },
            colleagueEtag)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            Assert.Equal("application/problem+json", denied.Content.Headers.ContentType?.MediaType);
            Assert.Equal("resource.forbidden", (await RbacApi.JsonAsync(denied)).GetProperty("code").GetString());
        }

        var after = await scenario.ReadTaskAsync(colleagueTask);
        Assert.NotNull(after);
        Assert.Equal(before!.Status, after!.Status);
        Assert.Equal(before.RowVersion, after.RowVersion);

        // Matching success: EmployeeA transitions their own task.
        var ownEtag = await scenario.GetTaskEtagAsync(scenario.EmployeeAClient, projectId, scenario.VisibleTask1);
        using var own = await scenario.EmployeeAClient.SendAsync(Phase11Scenario.PutJson(
            $"/api/projects/{projectId}/tasks/{scenario.VisibleTask1}/status",
            new { status = "InProgress" },
            ownEtag));
        Assert.Equal(HttpStatusCode.NoContent, own.StatusCode);
        Assert.Equal(TaskItemStatus.InProgress, (await scenario.ReadTaskAsync(scenario.VisibleTask1))!.Status);
    }

    [Fact]
    public async Task Denied_project_delete_leaves_project_unchanged_and_manager_delete_succeeds()
    {
        await using var scenario = await Phase11Scenario.CreateAsync(factory);
        var projectId = scenario.ProjectP1;
        var before = await scenario.ReadProjectAsync(projectId);
        Assert.NotNull(before);
        var etag = await scenario.GetProjectEtagAsync(scenario.ManagerClient, projectId);

        // EmployeeA lacks the global Projects.Delete capability.
        using (var denied = await scenario.EmployeeAClient.SendAsync(
            ProjectApiClient.Delete($"/api/projects/{projectId}", etag)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            Assert.Equal("application/problem+json", denied.Content.Headers.ContentType?.MediaType);
            Assert.Equal("auth.forbidden", (await RbacApi.JsonAsync(denied)).GetProperty("code").GetString());
        }

        Assert.True(await scenario.ProjectExistsAsync(projectId));
        var after = await scenario.ReadProjectAsync(projectId);
        Assert.NotNull(after);
        Assert.Equal(before!.Name, after!.Name);
        Assert.Equal(before.Description, after.Description);
        Assert.Equal(before.RowVersion, after.RowVersion);

        // Matching success: the manager deletes a fresh empty project.
        var emptyProject = await scenario.CreateProjectAsync(scenario.ManagerClient, "Phase11 Empty Project");
        await scenario.RefreshAsync(scenario.Manager);
        var emptyEtag = await scenario.GetProjectEtagAsync(scenario.ManagerClient, emptyProject);
        using (var deleted = await scenario.ManagerClient.SendAsync(
            ProjectApiClient.Delete($"/api/projects/{emptyProject}", emptyEtag)))
        {
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }

        Assert.False(await scenario.ProjectExistsAsync(emptyProject));
    }

    [Fact]
    public async Task Denied_membership_changes_leave_members_unchanged_and_manager_add_succeeds()
    {
        await using var scenario = await Phase11Scenario.CreateAsync(factory);
        var projectId = scenario.ProjectP1;
        var beforeMembers = await scenario.ReadMembersAsync(projectId);
        var beforeCount = await scenario.CountMembersAsync(projectId);
        var employeeAEtag = await scenario.GetMemberEtagAsync(scenario.ManagerClient, projectId, scenario.EmployeeA.Id);

        // Leader has no Members.Manage, so add, role change and deactivate are all refused at the capability gate.
        using (var add = await scenario.LeaderClient.SendAsync(Phase11Scenario.PostJson(
            $"/api/projects/{projectId}/members",
            new { userId = scenario.NonMember.Id, responsibility = RbacCatalog.Employee })))
        {
            Assert.Equal(HttpStatusCode.Forbidden, add.StatusCode);
            Assert.Equal("application/problem+json", add.Content.Headers.ContentType?.MediaType);
            Assert.Equal("auth.forbidden", (await RbacApi.JsonAsync(add)).GetProperty("code").GetString());
        }

        using (var role = await scenario.LeaderClient.SendAsync(Phase11Scenario.PutJson(
            $"/api/projects/{projectId}/members/{scenario.EmployeeA.Id}/role",
            new { responsibility = RbacCatalog.TeamLeader },
            employeeAEtag)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, role.StatusCode);
            Assert.Equal("auth.forbidden", (await RbacApi.JsonAsync(role)).GetProperty("code").GetString());
        }

        using (var deactivate = await scenario.LeaderClient.SendAsync(
            ProjectApiClient.Delete($"/api/projects/{projectId}/members/{scenario.EmployeeA.Id}", employeeAEtag)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, deactivate.StatusCode);
            Assert.Equal("auth.forbidden", (await RbacApi.JsonAsync(deactivate)).GetProperty("code").GetString());
        }

        var afterMembers = await scenario.ReadMembersAsync(projectId);
        Assert.Equal(beforeCount, await scenario.CountMembersAsync(projectId));
        Assert.Equal(beforeMembers.Count, afterMembers.Count);
        for (var index = 0; index < beforeMembers.Count; index++)
        {
            Assert.Equal(beforeMembers[index].UserId, afterMembers[index].UserId);
            Assert.Equal(beforeMembers[index].Responsibility, afterMembers[index].Responsibility);
            Assert.Equal(beforeMembers[index].IsActive, afterMembers[index].IsActive);
            Assert.Equal(beforeMembers[index].RowVersion, afterMembers[index].RowVersion);
        }

        // Matching success: the manager adds a new member.
        using var added = await scenario.ManagerClient.PostAsJsonAsync(
            $"/api/projects/{projectId}/members",
            new { userId = scenario.NonMember.Id, responsibility = RbacCatalog.Employee });
        Assert.Equal(HttpStatusCode.Created, added.StatusCode);
        Assert.Equal(beforeCount + 1, await scenario.CountMembersAsync(projectId));
    }

    [Fact]
    public async Task Denied_grant_and_role_administration_leave_state_unchanged()
    {
        await using var rbac = await RbacScope.CreateAsync(factory);
        await using var scenario = await Phase11Scenario.CreateAsync(factory);

        var target = await TestUsers.CreateAsync(factory);
        var seededGrantId = await scenario.SeedGrantAsync(target.Id, scenario.Manager.Id, PermissionCodes.TasksCreate);
        var grantsBefore = await scenario.CountGrantsAsync(target.Id);
        Assert.Equal(1, grantsBefore);

        // Viewer lacks Grants.Manage: creating and revoking grants are refused by the capability gate.
        using (var create = await scenario.ViewerClient.PostAsJsonAsync(
            $"/api/admin/users/{target.Id}/grants",
            new
            {
                permissionCode = PermissionCodes.TasksCreate,
                reason = "Denied grant",
                expiresAtUtc = DateTimeOffset.UtcNow.AddHours(1),
            }))
        {
            Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
            Assert.Equal("application/problem+json", create.Content.Headers.ContentType?.MediaType);
            Assert.Equal("permission.denied", (await RbacApi.JsonAsync(create)).GetProperty("code").GetString());
        }

        using (var revoke = await scenario.ViewerClient.DeleteAsync(
            $"/api/admin/users/{target.Id}/grants/{seededGrantId}"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, revoke.StatusCode);
            Assert.Equal("permission.denied", (await RbacApi.JsonAsync(revoke)).GetProperty("code").GetString());
        }

        Assert.Equal(grantsBefore, await scenario.CountGrantsAsync(target.Id));

        // Admin lacks Roles.AssignPrivileged: assigning a privileged role is refused and roles stay unchanged.
        Assert.Empty(await scenario.ReadUserRolesAsync(target.Id));
        using (var privileged = await scenario.AdminClient.PutAsync(
            $"/api/admin/users/{target.Id}/roles/{RbacApi.RoleId(RbacCatalog.Admin)}",
            content: null))
        {
            Assert.Equal(HttpStatusCode.Forbidden, privileged.StatusCode);
            Assert.Equal("permission.denied", (await RbacApi.JsonAsync(privileged)).GetProperty("code").GetString());
        }

        Assert.Empty(await scenario.ReadUserRolesAsync(target.Id));

        // The privileged-role denial is identity-sensitive and must leave a denial audit row for the target.
        var audits = await scenario.ReadAuditForAsync(target.Id.ToString());
        Assert.Contains(audits, log =>
            log.Action == AuditActions.SensitiveDenial
            && log.Outcome == AuditOutcomes.Denied
            && log.ActorId == scenario.Admin.Id);

        // Matching success: the admin assigns an ordinary role.
        using (var ordinary = await scenario.AdminClient.PutAsync(
            $"/api/admin/users/{target.Id}/roles/{RbacApi.RoleId(RbacCatalog.Viewer)}",
            content: null))
        {
            Assert.Equal(HttpStatusCode.NoContent, ordinary.StatusCode);
        }

        Assert.Contains(RbacCatalog.Viewer, await scenario.ReadUserRolesAsync(target.Id));
    }

    [Fact]
    public async Task Identity_sensitive_denial_is_audited_and_leaves_account_active()
    {
        await using var scenario = await Phase11Scenario.CreateAsync(factory);
        var adminId = scenario.Admin.Id;
        Assert.True(await scenario.ReadUserIsActiveAsync(adminId));

        // An admin cannot deactivate their own account; the refusal is a security event in its own right.
        using (var denied = await scenario.AdminClient.PostAsync($"/api/admin/users/{adminId}/deactivate", null))
        {
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            Assert.Equal("application/problem+json", denied.Content.Headers.ContentType?.MediaType);
            Assert.Equal("account.self_deactivation", (await RbacApi.JsonAsync(denied)).GetProperty("code").GetString());
        }

        Assert.True(await scenario.ReadUserIsActiveAsync(adminId));

        var audits = await scenario.ReadAuditForAsync(adminId.ToString());
        Assert.Contains(audits, log =>
            log.Action == AuditActions.SensitiveDenial
            && log.Outcome == AuditOutcomes.Denied
            && log.ActorId == adminId);
    }
}
