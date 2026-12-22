using Microsoft.Extensions.DependencyInjection;
using TaskFlow.API.Tests.Infrastructure;
using TaskFlow.Application.Abstractions;

namespace TaskFlow.API.Tests;

[Collection(SqlCollection.Name)]
public sealed class ReadScopeApiTests(TaskFlowApiFactory factory)
{
    [Fact]
    public async Task Readers_apply_current_membership_scope_in_the_database()
    {
        await using var scenario = await ResourceScenario.CreateAsync(factory);
        using var scope = factory.Services.CreateScope();
        var taskReader = scope.ServiceProvider.GetRequiredService<ITaskReader>();
        var memberReader = scope.ServiceProvider.GetRequiredService<IProjectMemberReader>();
        var cancellationToken = CancellationToken.None;

        var nonMemberTasks = await taskReader.ListAsync(
            scenario.ProjectP, scenario.NonMember.Id, 0, 100, null, null, cancellationToken);
        Assert.Empty(nonMemberTasks.Items);
        Assert.Equal(0, nonMemberTasks.TotalCount);

        var inactiveTasks = await taskReader.ListAsync(
            scenario.ProjectP, scenario.InactiveMember.Id, 0, 100, null, null, cancellationToken);
        Assert.Empty(inactiveTasks.Items);
        Assert.Equal(0, inactiveTasks.TotalCount);

        var employeeTasks = await taskReader.ListAsync(
            scenario.ProjectP, scenario.EmployeeA.Id, 0, 100, null, null, cancellationToken);
        Assert.NotEmpty(employeeTasks.Items);
        Assert.All(employeeTasks.Items, task => Assert.Equal(scenario.EmployeeA.Id, task.AssigneeId));

        var employeeMembers = await memberReader.ListAsync(
            scenario.ProjectP, scenario.EmployeeA.Id, 0, 100, null, cancellationToken);
        Assert.Empty(employeeMembers.Items);
        Assert.Equal(0, employeeMembers.TotalCount);

        var managerMembers = await memberReader.ListAsync(
            scenario.ProjectP, scenario.Manager.Id, 0, 100, null, cancellationToken);
        Assert.NotEmpty(managerMembers.Items);
    }
}
