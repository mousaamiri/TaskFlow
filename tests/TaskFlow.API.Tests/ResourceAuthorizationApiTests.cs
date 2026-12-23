using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using TaskFlow.API.Tests.Infrastructure;
using TaskFlow.Domain.Projects;
using TaskFlow.Domain.Tasks;

namespace TaskFlow.API.Tests;

[Collection(SqlCollection.Name)]
public sealed class ResourceAuthorizationApiTests(TaskFlowApiFactory factory)
{
    [Fact]
    public async Task Member_reactivation_requires_the_current_etag()
    {
        await using var scenario = await ResourceScenario.CreateAsync(factory);
        var projectId = await scenario.CreateProjectAsync(scenario.ManagerClient, "Reactivation project");
        await scenario.RefreshAsync(scenario.Manager);
        var userId = scenario.EmployeeA.Id;
        await scenario.AddMemberAsync(scenario.ManagerClient, projectId, userId, "Employee");
        var staleEtag = await scenario.GetMemberEtagAsync(scenario.ManagerClient, projectId, userId);
        var url = $"/api/projects/{projectId}/members";
        using (var deactivate = await scenario.ManagerClient.SendAsync(ProjectApiClient.Delete($"{url}/{userId}", staleEtag)))
        {
            Assert.Equal(HttpStatusCode.NoContent, deactivate.StatusCode);
        }

        var body = new { userId, responsibility = "TeamLeader" };
        using (var missing = await scenario.ManagerClient.SendAsync(ResourceScenario.PostJson(url, body)))
        {
            Assert.Equal((HttpStatusCode)428, missing.StatusCode);
            Assert.Equal("member.if_match.required", (await RbacApi.JsonAsync(missing)).GetProperty("code").GetString());
        }

        using (var stale = await scenario.ManagerClient.SendAsync(ResourceScenario.PostJson(url, body, staleEtag)))
        {
            Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
            Assert.Equal("member.version_mismatch", (await RbacApi.JsonAsync(stale)).GetProperty("code").GetString());
        }

        var currentEtag = await scenario.GetMemberEtagAsync(scenario.ManagerClient, projectId, userId);
        using var reactivated = await scenario.ManagerClient.SendAsync(ResourceScenario.PostJson(url, body, currentEtag));
        Assert.Equal(HttpStatusCode.Created, reactivated.StatusCode);
        var member = await scenario.ReadMemberAsync(projectId, userId);
        Assert.NotNull(member);
        Assert.True(member.IsActive);
        Assert.Equal(ProjectResponsibility.TeamLeader, member.Responsibility);
    }

    [Fact]
    public async Task Employee_with_TasksUpdate_changes_only_their_own_task_and_colleagues_task_is_403_and_unchanged()
    {
        await using var scenario = await ResourceScenario.CreateAsync(factory);

        // Positive: the employee transitions their own task in an active-membership project.
        var etagA = await scenario.GetTaskEtagAsync(scenario.EmployeeAClient, scenario.ProjectP, scenario.TaskA);
        using (var own = await scenario.EmployeeAClient.SendAsync(ResourceScenario.PutJson(
            $"/api/projects/{scenario.ProjectP}/tasks/{scenario.TaskA}/status",
            new { status = "InProgress" },
            etagA)))
        {
            Assert.Equal(HttpStatusCode.NoContent, own.StatusCode);
        }

        var ownAfter = await scenario.ReadTaskAsync(scenario.TaskA);
        Assert.Equal(TaskItemStatus.InProgress, ownAfter!.Status);

        // Negative: a colleague's task with a valid ETag is 403 and neither data nor row version changes.
        var colleagueBefore = await scenario.ReadTaskAsync(scenario.TaskB);
        var etagB = await scenario.GetTaskEtagAsync(scenario.ManagerClient, scenario.ProjectP, scenario.TaskB);
        using (var colleague = await scenario.EmployeeAClient.SendAsync(ResourceScenario.PutJson(
            $"/api/projects/{scenario.ProjectP}/tasks/{scenario.TaskB}/status",
            new { status = "InProgress" },
            etagB)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, colleague.StatusCode);
            Assert.Equal("application/problem+json", colleague.Content.Headers.ContentType?.MediaType);
            Assert.Equal("resource.forbidden", (await RbacApi.JsonAsync(colleague)).GetProperty("code").GetString());
        }

        var colleagueAfter = await scenario.ReadTaskAsync(scenario.TaskB);
        Assert.Equal(colleagueBefore!.Status, colleagueAfter!.Status);
        Assert.Equal(colleagueBefore.RowVersion, colleagueAfter.RowVersion);
    }

    [Fact]
    public async Task Creator_but_not_assignee_and_unassigned_tasks_are_outside_the_employee_scope()
    {
        await using var scenario = await ResourceScenario.CreateAsync(factory);

        // CreatedBy is employee A, but the task is assigned to B: A is forbidden to transition and cannot read it.
        var etagCreatedByA = await scenario.GetTaskEtagAsync(
            scenario.ManagerClient,
            scenario.ProjectP,
            scenario.TaskCreatedByAAssignedToB);
        using (var transition = await scenario.EmployeeAClient.SendAsync(ResourceScenario.PutJson(
            $"/api/projects/{scenario.ProjectP}/tasks/{scenario.TaskCreatedByAAssignedToB}/status",
            new { status = "InProgress" },
            etagCreatedByA)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, transition.StatusCode);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await scenario.EmployeeAClient.GetAsync(
            $"/api/projects/{scenario.ProjectP}/tasks/{scenario.TaskCreatedByAAssignedToB}")).StatusCode);

        // CreatedBy is employee A and the task is unassigned: still outside the employee scope.
        var etagUnassignedByA = await scenario.GetTaskEtagAsync(
            scenario.ManagerClient,
            scenario.ProjectP,
            scenario.TaskCreatedByAUnassigned);
        using (var transition = await scenario.EmployeeAClient.SendAsync(ResourceScenario.PutJson(
            $"/api/projects/{scenario.ProjectP}/tasks/{scenario.TaskCreatedByAUnassigned}/status",
            new { status = "InProgress" },
            etagUnassignedByA)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, transition.StatusCode);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await scenario.EmployeeAClient.GetAsync(
            $"/api/projects/{scenario.ProjectP}/tasks/{scenario.TaskCreatedByAUnassigned}")).StatusCode);

        // An unassigned task is also hidden from the employee on the detail endpoint.
        Assert.Equal(HttpStatusCode.NotFound, (await scenario.EmployeeAClient.GetAsync(
            $"/api/projects/{scenario.ProjectP}/tasks/{scenario.TaskUnassigned}")).StatusCode);

        // The employee can still read their own task.
        Assert.Equal(HttpStatusCode.OK, (await scenario.EmployeeAClient.GetAsync(
            $"/api/projects/{scenario.ProjectP}/tasks/{scenario.TaskA}")).StatusCode);

        // The manager can read the unassigned task.
        Assert.Equal(HttpStatusCode.OK, (await scenario.ManagerClient.GetAsync(
            $"/api/projects/{scenario.ProjectP}/tasks/{scenario.TaskUnassigned}")).StatusCode);
    }

    [Fact]
    public async Task Task_from_another_project_under_the_wrong_parent_is_404_for_an_actor_allowed_on_the_parent()
    {
        await using var scenario = await ResourceScenario.CreateAsync(factory);

        // Manager is allowed on both P and Q, but the task id from Q does not exist under P.
        Assert.Equal(HttpStatusCode.NotFound, (await scenario.ManagerClient.GetAsync(
            $"/api/projects/{scenario.ProjectP}/tasks/{scenario.TaskQ}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await scenario.EmployeeAClient.GetAsync(
            $"/api/projects/{scenario.ProjectP}/tasks/{scenario.TaskQ}")).StatusCode);

        var etagQ = await scenario.GetTaskEtagAsync(scenario.ManagerClient, scenario.ProjectQ, scenario.TaskQ);
        using (var transition = await scenario.ManagerClient.SendAsync(ResourceScenario.PutJson(
            $"/api/projects/{scenario.ProjectP}/tasks/{scenario.TaskQ}/status",
            new { status = "InProgress" },
            etagQ)))
        {
            Assert.Equal(HttpStatusCode.NotFound, transition.StatusCode);
            Assert.Equal("task.not_found", (await RbacApi.JsonAsync(transition)).GetProperty("code").GetString());
        }

        // And the reverse: a task from P under Q.
        Assert.Equal(HttpStatusCode.NotFound, (await scenario.ManagerClient.GetAsync(
            $"/api/projects/{scenario.ProjectQ}/tasks/{scenario.TaskA}")).StatusCode);

        // The task in Q is untouched.
        Assert.Equal(TaskItemStatus.Todo, (await scenario.ReadTaskAsync(scenario.TaskQ))!.Status);
    }

    [Fact]
    public async Task Lists_search_totals_and_paging_never_leak_out_of_scope_tasks_or_projects()
    {
        await using var scenario = await ResourceScenario.CreateAsync(factory);

        // Employee A sees only their own task in P; totalCount matches the filtered scope.
        var employeeList = await scenario.EmployeeAClient.GetFromJsonAsync<JsonElement>(
            $"/api/projects/{scenario.ProjectP}/tasks?pageSize=100");
        Assert.Equal(1, employeeList.GetProperty("totalCount").GetInt32());
        Assert.Equal(
            scenario.TaskA,
            Assert.Single(employeeList.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());

        // Search for a colleague's title returns nothing, not even a hint that the task exists.
        var search = await scenario.EmployeeAClient.GetFromJsonAsync<JsonElement>(
            $"/api/projects/{scenario.ProjectP}/tasks?search=Task%20B");
        Assert.Equal(0, search.GetProperty("totalCount").GetInt32());
        Assert.Empty(search.GetProperty("items").EnumerateArray());

        // Page 2 is empty and totalCount stays within the employee scope.
        var page2 = await scenario.EmployeeAClient.GetFromJsonAsync<JsonElement>(
            $"/api/projects/{scenario.ProjectP}/tasks?offset=1&pageSize=1");
        Assert.Empty(page2.GetProperty("items").EnumerateArray());
        Assert.Equal(1, page2.GetProperty("totalCount").GetInt32());

        // The viewer sees every task in the project (read scope is the whole project).
        var viewerList = await scenario.ViewerClient.GetFromJsonAsync<JsonElement>(
            $"/api/projects/{scenario.ProjectP}/tasks?pageSize=100");
        Assert.Equal(6, viewerList.GetProperty("totalCount").GetInt32());

        // The project list is membership-filtered: employee A sees P but not Q.
        var projects = await scenario.EmployeeAClient.GetFromJsonAsync<JsonElement>("/api/projects?pageSize=100");
        Assert.Equal(1, projects.GetProperty("totalCount").GetInt32());
        Assert.Equal(
            scenario.ProjectP,
            Assert.Single(projects.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());

        // /api/me/tasks returns only tasks assigned to the actor in active-membership projects.
        var myTasks = await scenario.EmployeeAClient.GetFromJsonAsync<JsonElement>("/api/me/tasks?pageSize=100");
        Assert.Equal(1, myTasks.GetProperty("totalCount").GetInt32());
        Assert.Equal(
            scenario.TaskA,
            Assert.Single(myTasks.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());

        // Non-members and inactive members cannot see the project, its tasks or its task list.
        Assert.Equal(HttpStatusCode.NotFound, (await scenario.NonMemberClient.GetAsync(
            $"/api/projects/{scenario.ProjectP}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await scenario.NonMemberClient.GetAsync(
            $"/api/projects/{scenario.ProjectP}/tasks")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await scenario.InactiveMemberClient.GetAsync(
            $"/api/projects/{scenario.ProjectP}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await scenario.InactiveMemberClient.GetAsync(
            $"/api/projects/{scenario.ProjectP}/tasks")).StatusCode);

        // An active member of P cannot see project Q.
        Assert.Equal(HttpStatusCode.NotFound, (await scenario.EmployeeAClient.GetAsync(
            $"/api/projects/{scenario.ProjectQ}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await scenario.EmployeeAClient.GetAsync(
            $"/api/projects/{scenario.ProjectQ}/tasks")).StatusCode);

        // The manager sees both projects they created.
        var managerProjects = await scenario.ManagerClient.GetFromJsonAsync<JsonElement>("/api/projects?pageSize=100");
        Assert.Equal(2, managerProjects.GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task List_scope_and_detail_scope_agree_for_the_employee()
    {
        await using var scenario = await ResourceScenario.CreateAsync(factory);

        var list = await scenario.EmployeeAClient.GetFromJsonAsync<JsonElement>(
            $"/api/projects/{scenario.ProjectP}/tasks?pageSize=100");
        var visibleIds = list.GetProperty("items").EnumerateArray()
            .Select(item => item.GetProperty("id").GetGuid())
            .ToHashSet();

        foreach (var taskId in new[]
                 {
                     scenario.TaskA,
                     scenario.TaskB,
                     scenario.TaskUnassigned,
                     scenario.TaskDone,
                     scenario.TaskCreatedByAUnassigned,
                     scenario.TaskCreatedByAAssignedToB,
                 })
        {
            var status = (await scenario.EmployeeAClient.GetAsync(
                $"/api/projects/{scenario.ProjectP}/tasks/{taskId}")).StatusCode;
            Assert.Equal(visibleIds.Contains(taskId) ? HttpStatusCode.OK : HttpStatusCode.NotFound, status);
        }
    }
}
