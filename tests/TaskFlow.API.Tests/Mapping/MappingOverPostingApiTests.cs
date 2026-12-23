using System.Net;
using System.Net.Http.Json;
using TaskFlow.API.Tests.Infrastructure;

namespace TaskFlow.API.Tests.Mapping;

[Collection(SqlCollection.Name)]
public sealed class MappingOverPostingApiTests(TaskFlowApiFactory factory)
{
    [Fact]
    public async Task Create_requests_ignore_server_controlled_fields()
    {
        await using var scenario = await ResourceScenario.CreateAsync(factory);
        var attackerId = Guid.NewGuid();

        using var createProject = await scenario.ManagerClient.PostAsJsonAsync(
            "/api/projects",
            new
            {
                name = "Overpost project",
                description = (string?)null,
                id = attackerId,
                createdAtUtc = "2000-01-01T00:00:00Z",
                rowVersion = "AQID",
                accessVersion = 999L,
            });
        Assert.Equal(HttpStatusCode.Created, createProject.StatusCode);
        var projectId = (await RbacApi.JsonAsync(createProject)).GetProperty("id").GetGuid();
        Assert.NotEqual(attackerId, projectId);

        // Creating the project bumped the manager's access version; re-mint before the follow-up reads.
        await scenario.RefreshAsync(scenario.Manager);

        using var getProject = await scenario.ManagerClient.GetAsync($"/api/projects/{projectId}");
        Assert.Equal(HttpStatusCode.OK, getProject.StatusCode);
        var project = await RbacApi.JsonAsync(getProject);
        Assert.Equal(projectId, project.GetProperty("id").GetGuid());
        Assert.True(project.GetProperty("createdAtUtc").GetDateTimeOffset().Year >= 2024);
        Assert.False(project.TryGetProperty("accessVersion", out _));

        using var createTask = await scenario.ManagerClient.PostAsJsonAsync(
            $"/api/projects/{scenario.ProjectP}/tasks",
            new
            {
                title = "Overpost task",
                description = (string?)null,
                assigneeId = (Guid?)null,
                dueAtUtc = (DateTimeOffset?)null,
                projectId = scenario.ProjectQ,
                createdBy = scenario.EmployeeA.Id,
                status = "Done",
                rowVersion = "AQID",
                accessVersion = 999L,
            });
        Assert.Equal(HttpStatusCode.Created, createTask.StatusCode);
        var taskId = (await RbacApi.JsonAsync(createTask)).GetProperty("id").GetGuid();

        using var getTask = await scenario.ManagerClient.GetAsync(
            $"/api/projects/{scenario.ProjectP}/tasks/{taskId}");
        Assert.Equal(HttpStatusCode.OK, getTask.StatusCode);
        var task = await RbacApi.JsonAsync(getTask);
        Assert.Equal(scenario.ProjectP, task.GetProperty("projectId").GetGuid());
        Assert.Equal(scenario.Manager.Id, task.GetProperty("createdBy").GetGuid());
        Assert.Equal("Todo", task.GetProperty("status").GetString());
        Assert.True(task.TryGetProperty("etag", out _));
        Assert.False(task.TryGetProperty("rowVersion", out _));
        Assert.False(task.TryGetProperty("accessVersion", out _));

        using var createMember = await scenario.ManagerClient.PostAsJsonAsync(
            $"/api/projects/{scenario.ProjectP}/members",
            new
            {
                userId = scenario.NonMember.Id,
                responsibility = "Employee",
                projectId = scenario.ProjectQ,
                isActive = false,
                joinedAtUtc = "2000-01-01T00:00:00Z",
                accessVersion = 999L,
            });
        Assert.Equal(HttpStatusCode.Created, createMember.StatusCode);

        using var getMembers = await scenario.ManagerClient.GetAsync(
            $"/api/projects/{scenario.ProjectP}/members?pageSize=100");
        Assert.Equal(HttpStatusCode.OK, getMembers.StatusCode);
        var members = await RbacApi.JsonAsync(getMembers);
        var member = members.GetProperty("items").EnumerateArray()
            .Single(item => item.GetProperty("userId").GetGuid() == scenario.NonMember.Id);
        Assert.Equal(scenario.ProjectP, member.GetProperty("projectId").GetGuid());
        Assert.True(member.GetProperty("isActive").GetBoolean());
        Assert.True(member.GetProperty("joinedAtUtc").GetDateTimeOffset().Year >= 2024);
        Assert.False(member.TryGetProperty("accessVersion", out _));
    }
}
