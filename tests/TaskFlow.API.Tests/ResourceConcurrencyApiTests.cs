using System.Net;
using System.Net.Http.Headers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow.API.Tests.Infrastructure;
using TaskFlow.Application.Rbac;
using TaskFlow.Domain.Projects;
using TaskFlow.Domain.Tasks;
using TaskFlow.Infrastructure.Persistence;

namespace TaskFlow.API.Tests;

[Collection(SqlCollection.Name)]
public sealed class ResourceConcurrencyApiTests(TaskFlowApiFactory factory)
{
    [Fact]
    public async Task Two_managers_cannot_both_be_demoted_concurrently_and_one_manager_remains()
    {
        await using var scenario = await ResourceScenario.CreateAsync(factory);
        var project = await scenario.CreateProjectAsync(scenario.ManagerClient, "Concurrency managers");
        await scenario.RefreshAsync(scenario.Manager);
        var secondManager = await TestUsers.CreateAsync(factory, RbacCatalog.ProjectManager);
        using var secondManagerClient = await TestUsers.CreateClientForUserAsync(factory, secondManager);
        await scenario.AddMemberAsync(scenario.ManagerClient, project, secondManager.Id, RbacCatalog.ProjectManager);
        await RefreshTokenAsync(secondManagerClient, secondManager.Id);

        var managerEtag = await scenario.GetMemberEtagAsync(scenario.ManagerClient, project, scenario.Manager.Id);
        var secondEtag = await scenario.GetMemberEtagAsync(scenario.ManagerClient, project, secondManager.Id);

        await using var held = await ProjectLockCoordinator.HoldAsync(factory, project);
        var first = scenario.ManagerClient.SendAsync(ResourceScenario.PutJson(
            $"/api/projects/{project}/members/{secondManager.Id}/role",
            new { responsibility = "Employee" },
            secondEtag));
        var second = secondManagerClient.SendAsync(ResourceScenario.PutJson(
            $"/api/projects/{project}/members/{scenario.Manager.Id}/role",
            new { responsibility = "Employee" },
            managerEtag));

        await held.WaitUntilBlockedAsync(2, TimeSpan.FromSeconds(10));
        await held.ReleaseAsync();

        using var firstResponse = await first;
        using var secondResponse = await second;

        var statuses = new[] { firstResponse.StatusCode, secondResponse.StatusCode };
        Assert.Equal(1, statuses.Count(status => status == HttpStatusCode.NoContent));
        Assert.Equal(1, statuses.Count(status => status == HttpStatusCode.Forbidden));

        // The database proves exactly one active manager remains, never zero.
        Assert.Equal(1, await CountActiveManagersAsync(project));
        var managerMembership = await scenario.ReadMemberAsync(project, scenario.Manager.Id);
        var secondMembership = await scenario.ReadMemberAsync(project, secondManager.Id);
        Assert.Equal(1, new[] { managerMembership!, secondMembership! }.Count(m => m.IsActive && m.Responsibility == ProjectResponsibility.ProjectManager));
    }

    [Fact]
    public async Task Deactivation_and_assignment_cannot_both_succeed_and_no_open_task_stays_with_an_inactive_member()
    {
        await using var scenario = await ResourceScenario.CreateAsync(factory);
        var project = await scenario.CreateProjectAsync(scenario.ManagerClient, "Concurrency deactivate");
        await scenario.RefreshAsync(scenario.Manager);
        await scenario.AddMemberAsync(scenario.ManagerClient, project, scenario.EmployeeB.Id, RbacCatalog.Employee);
        var task = await scenario.CreateTaskAsync(scenario.ManagerClient, project, "Race task", null);

        var memberEtag = await scenario.GetMemberEtagAsync(scenario.ManagerClient, project, scenario.EmployeeB.Id);
        var taskEtag = await scenario.GetTaskEtagAsync(scenario.ManagerClient, project, task);

        await using var held = await ProjectLockCoordinator.HoldAsync(factory, project);
        var deactivate = scenario.ManagerClient.SendAsync(
            ProjectApiClient.Delete($"/api/projects/{project}/members/{scenario.EmployeeB.Id}", memberEtag));
        var assign = scenario.ManagerClient.SendAsync(ResourceScenario.PutJson(
            $"/api/projects/{project}/tasks/{task}/assignee",
            new { assigneeId = scenario.EmployeeB.Id },
            taskEtag));

        await held.WaitUntilBlockedAsync(2, TimeSpan.FromSeconds(10));
        await held.ReleaseAsync();

        using var deactivateResponse = await deactivate;
        using var assignResponse = await assign;

        var statuses = new[] { deactivateResponse.StatusCode, assignResponse.StatusCode };
        Assert.Equal(1, statuses.Count(status => status == HttpStatusCode.NoContent));
        Assert.Equal(1, statuses.Count(status => status == HttpStatusCode.Conflict));

        var membership = await scenario.ReadMemberAsync(project, scenario.EmployeeB.Id);
        var storedTask = await scenario.ReadTaskAsync(task);
        Assert.False(!membership!.IsActive && storedTask!.AssigneeId == scenario.EmployeeB.Id);
        if (!membership.IsActive)
        {
            Assert.Null(storedTask!.AssigneeId);
        }
    }

    [Fact]
    public async Task Responsibility_change_and_employee_write_are_serialized_without_an_unauthorized_change()
    {
        await using var scenario = await ResourceScenario.CreateAsync(factory);
        var project = await scenario.CreateProjectAsync(scenario.ManagerClient, "Concurrency role");
        await scenario.RefreshAsync(scenario.Manager);
        await scenario.AddMemberAsync(scenario.ManagerClient, project, scenario.EmployeeA.Id, RbacCatalog.Employee);
        await scenario.RefreshAsync(scenario.EmployeeA);
        var task = await scenario.CreateTaskAsync(scenario.ManagerClient, project, "Employee task", scenario.EmployeeA.Id);

        var taskEtag = await scenario.GetTaskEtagAsync(scenario.EmployeeAClient, project, task);

        await using var held = await ProjectLockCoordinator.HoldAsync(factory, project);
        var write = scenario.EmployeeAClient.SendAsync(ResourceScenario.PutJson(
            $"/api/projects/{project}/tasks/{task}/status",
            new { status = "InProgress" },
            taskEtag));

        await held.WaitUntilBlockedAsync(1, TimeSpan.FromSeconds(10));
        await held.ExecuteNonQueryAsync(
            "UPDATE ProjectMembers SET Responsibility = @responsibility WHERE ProjectId = @projectId AND UserId = @userId",
            ("@responsibility", nameof(ProjectResponsibility.Viewer)),
            ("@projectId", project),
            ("@userId", scenario.EmployeeA.Id));
        await held.ReleaseAsync();

        using var writeResponse = await write;

        Assert.Equal(HttpStatusCode.Forbidden, writeResponse.StatusCode);

        var membership = await scenario.ReadMemberAsync(project, scenario.EmployeeA.Id);
        var storedTask = await scenario.ReadTaskAsync(task);
        Assert.Equal(ProjectResponsibility.Viewer, membership!.Responsibility);
        Assert.Equal(TaskItemStatus.Todo, storedTask!.Status);
    }

    [Fact]
    public async Task Stale_row_version_is_rejected_with_412_and_the_first_change_is_kept()
    {
        await using var scenario = await ResourceScenario.CreateAsync(factory);
        var staleEtag = await scenario.GetTaskEtagAsync(scenario.ManagerClient, scenario.ProjectP, scenario.TaskA);

        using (var first = await scenario.ManagerClient.SendAsync(ResourceScenario.PutJson(
            $"/api/projects/{scenario.ProjectP}/tasks/{scenario.TaskA}/status",
            new { status = "InProgress" },
            staleEtag)))
        {
            Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        }

        var afterFirst = await scenario.ReadTaskAsync(scenario.TaskA);
        using (var stale = await scenario.ManagerClient.SendAsync(ResourceScenario.PutJson(
            $"/api/projects/{scenario.ProjectP}/tasks/{scenario.TaskA}/status",
            new { status = "Done" },
            staleEtag)))
        {
            Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
            Assert.Equal("task.version_mismatch", (await RbacApi.JsonAsync(stale)).GetProperty("code").GetString());
        }

        var afterStale = await scenario.ReadTaskAsync(scenario.TaskA);
        Assert.Equal(TaskItemStatus.InProgress, afterStale!.Status);
        Assert.Equal(afterFirst!.RowVersion, afterStale.RowVersion);
    }

    private async Task<int> CountActiveManagersAsync(Guid projectId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        return await db.ProjectMembers.CountAsync(member =>
            member.ProjectId == projectId
            && member.IsActive
            && member.Responsibility == ProjectResponsibility.ProjectManager);
    }

    private async Task RefreshTokenAsync(HttpClient client, Guid userId)
    {
        var accessVersion = await TestUsers.GetAccessVersionAsync(factory, userId);
        var sessionId = await TestUsers.CreateSessionAsync(factory, userId, accessVersion);
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", JwtTestTokens.CreateValid(userId, accessVersion, sessionId));
    }
}
