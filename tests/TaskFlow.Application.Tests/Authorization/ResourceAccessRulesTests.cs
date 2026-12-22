using TaskFlow.Application.Authorization;
using TaskFlow.Application.Common;
using TaskFlow.Domain.Projects;

namespace TaskFlow.Application.Tests.Authorization;

public class ResourceAccessRulesTests
{
    private static readonly Guid ActorId = Guid.NewGuid();
    private static readonly Guid ProjectId = Guid.NewGuid();
    private static readonly Guid TaskId = Guid.NewGuid();
    private static readonly Guid OtherUserId = Guid.NewGuid();

    private static ResourceAccessRequest ProjectRequest(
        ResourceOperation operation,
        ProjectResponsibility? responsibility,
        bool isActiveMember = true,
        Guid? actorId = null,
        Guid? projectId = null) =>
        new(
            ResourceKind.Project,
            operation,
            actorId ?? ActorId,
            projectId ?? ProjectId,
            responsibility,
            isActiveMember);

    private static ResourceAccessRequest TaskRequest(
        ResourceOperation operation,
        ProjectResponsibility? responsibility,
        Guid? assigneeId,
        bool isActiveMember = true) =>
        new(
            ResourceKind.Task,
            operation,
            ActorId,
            ProjectId,
            responsibility,
            isActiveMember,
            TaskId,
            assigneeId,
            OtherUserId);

    public static TheoryData<ProjectResponsibility, ResourceOperation> ProjectMatrix => new()
    {
        { ProjectResponsibility.ProjectManager, ResourceOperation.ProjectRead },
        { ProjectResponsibility.ProjectManager, ResourceOperation.ProjectUpdate },
        { ProjectResponsibility.ProjectManager, ResourceOperation.ProjectDelete },
        { ProjectResponsibility.ProjectManager, ResourceOperation.MemberList },
        { ProjectResponsibility.ProjectManager, ResourceOperation.MemberManage },
        { ProjectResponsibility.TeamLeader, ResourceOperation.ProjectRead },
        { ProjectResponsibility.Employee, ResourceOperation.ProjectRead },
        { ProjectResponsibility.Viewer, ResourceOperation.ProjectRead },
    };

    [Theory]
    [MemberData(nameof(ProjectMatrix))]
    public void Decide_allows_the_project_operations_each_responsibility_permits(
        ProjectResponsibility responsibility,
        ResourceOperation operation)
    {
        var decision = ResourceAccessRules.Decide(ProjectRequest(operation, responsibility));

        Assert.True(decision.IsAllowed);
        Assert.Null(decision.Error);
    }

    public static TheoryData<ProjectResponsibility, ResourceOperation> ForbiddenProjectMatrix => new()
    {
        { ProjectResponsibility.TeamLeader, ResourceOperation.ProjectUpdate },
        { ProjectResponsibility.TeamLeader, ResourceOperation.ProjectDelete },
        { ProjectResponsibility.TeamLeader, ResourceOperation.MemberList },
        { ProjectResponsibility.TeamLeader, ResourceOperation.MemberManage },
        { ProjectResponsibility.Employee, ResourceOperation.ProjectUpdate },
        { ProjectResponsibility.Employee, ResourceOperation.ProjectDelete },
        { ProjectResponsibility.Employee, ResourceOperation.MemberList },
        { ProjectResponsibility.Employee, ResourceOperation.MemberManage },
        { ProjectResponsibility.Viewer, ResourceOperation.ProjectUpdate },
        { ProjectResponsibility.Viewer, ResourceOperation.ProjectDelete },
        { ProjectResponsibility.Viewer, ResourceOperation.MemberList },
        { ProjectResponsibility.Viewer, ResourceOperation.MemberManage },
    };

    [Theory]
    [MemberData(nameof(ForbiddenProjectMatrix))]
    public void Decide_forbids_project_writes_outside_the_local_responsibility_ceiling(
        ProjectResponsibility responsibility,
        ResourceOperation operation)
    {
        var decision = ResourceAccessRules.Decide(ProjectRequest(operation, responsibility));

        Assert.False(decision.IsAllowed);
        Assert.Equal(ErrorType.Forbidden, decision.Error!.Type);
        Assert.Equal("resource.forbidden", decision.Error.Code);
    }

    public static TheoryData<ProjectResponsibility, ResourceOperation> TaskWriteMatrix => new()
    {
        { ProjectResponsibility.ProjectManager, ResourceOperation.TaskCreate },
        { ProjectResponsibility.ProjectManager, ResourceOperation.TaskUpdate },
        { ProjectResponsibility.ProjectManager, ResourceOperation.TaskStatusChange },
        { ProjectResponsibility.ProjectManager, ResourceOperation.TaskAssign },
        { ProjectResponsibility.ProjectManager, ResourceOperation.TaskReopen },
        { ProjectResponsibility.TeamLeader, ResourceOperation.TaskCreate },
        { ProjectResponsibility.TeamLeader, ResourceOperation.TaskUpdate },
        { ProjectResponsibility.TeamLeader, ResourceOperation.TaskStatusChange },
        { ProjectResponsibility.TeamLeader, ResourceOperation.TaskAssign },
        { ProjectResponsibility.TeamLeader, ResourceOperation.TaskReopen },
    };

    [Theory]
    [MemberData(nameof(TaskWriteMatrix))]
    public void Decide_allows_task_writes_for_managers_and_leaders_regardless_of_assignee(
        ProjectResponsibility responsibility,
        ResourceOperation operation)
    {
        var decision = ResourceAccessRules.Decide(TaskRequest(operation, responsibility, OtherUserId));

        Assert.True(decision.IsAllowed);
    }

    [Fact]
    public void Decide_allows_an_employee_to_transition_their_own_task()
    {
        var decision = ResourceAccessRules.Decide(
            TaskRequest(ResourceOperation.TaskStatusChange, ProjectResponsibility.Employee, ActorId));

        Assert.True(decision.IsAllowed);
    }

    [Fact]
    public void Decide_forbids_an_employee_from_transitioning_a_colleagues_task()
    {
        var decision = ResourceAccessRules.Decide(
            TaskRequest(ResourceOperation.TaskStatusChange, ProjectResponsibility.Employee, OtherUserId));

        Assert.False(decision.IsAllowed);
        Assert.Equal(ErrorType.Forbidden, decision.Error!.Type);
        Assert.Equal("resource.forbidden", decision.Error.Code);
    }

    [Fact]
    public void Decide_hides_an_unassigned_task_from_an_employee_with_not_found()
    {
        var decision = ResourceAccessRules.Decide(
            TaskRequest(ResourceOperation.TaskRead, ProjectResponsibility.Employee, null));

        Assert.False(decision.IsAllowed);
        Assert.Equal(ErrorType.NotFound, decision.Error!.Type);
        Assert.Equal("task.not_found", decision.Error.Code);
    }

    [Fact]
    public void Decide_hides_a_colleagues_task_from_an_employee_with_not_found()
    {
        var decision = ResourceAccessRules.Decide(
            TaskRequest(ResourceOperation.TaskRead, ProjectResponsibility.Employee, OtherUserId));

        Assert.False(decision.IsAllowed);
        Assert.Equal(ErrorType.NotFound, decision.Error!.Type);
        Assert.Equal("task.not_found", decision.Error.Code);
    }

    [Fact]
    public void Decide_allows_an_employee_to_read_their_own_task()
    {
        var decision = ResourceAccessRules.Decide(
            TaskRequest(ResourceOperation.TaskRead, ProjectResponsibility.Employee, ActorId));

        Assert.True(decision.IsAllowed);
    }

    [Fact]
    public void Decide_uses_the_assignee_not_the_creator_for_the_employee_relationship()
    {
        // CreatedBy is OtherUserId (not the actor) and AssigneeId is the actor: still allowed.
        var decision = ResourceAccessRules.Decide(
            TaskRequest(ResourceOperation.TaskStatusChange, ProjectResponsibility.Employee, ActorId));

        Assert.True(decision.IsAllowed);
    }

    [Theory]
    [InlineData(ResourceOperation.TaskCreate)]
    [InlineData(ResourceOperation.TaskUpdate)]
    [InlineData(ResourceOperation.TaskAssign)]
    [InlineData(ResourceOperation.TaskReopen)]
    public void Decide_forbids_an_employee_from_any_task_write_other_than_a_status_transition(
        ResourceOperation operation)
    {
        var decision = ResourceAccessRules.Decide(
            TaskRequest(operation, ProjectResponsibility.Employee, ActorId));

        Assert.False(decision.IsAllowed);
        Assert.Equal(ErrorType.Forbidden, decision.Error!.Type);
    }

    [Theory]
    [InlineData(ResourceOperation.TaskCreate)]
    [InlineData(ResourceOperation.TaskUpdate)]
    [InlineData(ResourceOperation.TaskStatusChange)]
    [InlineData(ResourceOperation.TaskAssign)]
    [InlineData(ResourceOperation.TaskReopen)]
    public void Decide_forbids_a_local_viewer_from_every_task_write(ResourceOperation operation)
    {
        var decision = ResourceAccessRules.Decide(
            TaskRequest(operation, ProjectResponsibility.Viewer, ActorId));

        Assert.False(decision.IsAllowed);
        Assert.Equal(ErrorType.Forbidden, decision.Error!.Type);
    }

    [Fact]
    public void Decide_allows_a_local_viewer_to_read_any_task_in_the_project()
    {
        var decision = ResourceAccessRules.Decide(
            TaskRequest(ResourceOperation.TaskRead, ProjectResponsibility.Viewer, OtherUserId));

        Assert.True(decision.IsAllowed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Decide_hides_the_resource_from_a_non_member_or_inactive_member_uniformly(bool isActiveMember)
    {
        var projectDecision = ResourceAccessRules.Decide(
            ProjectRequest(ResourceOperation.ProjectRead, null, isActiveMember));
        var taskDecision = ResourceAccessRules.Decide(
            TaskRequest(ResourceOperation.TaskRead, null, ActorId, isActiveMember));

        Assert.Equal(ErrorType.NotFound, projectDecision.Error!.Type);
        Assert.Equal("project.not_found", projectDecision.Error.Code);
        Assert.Equal(ErrorType.NotFound, taskDecision.Error!.Type);
        Assert.Equal("task.not_found", taskDecision.Error.Code);
    }

    [Fact]
    public void Decide_hides_an_inactive_member_even_with_a_local_responsibility()
    {
        var decision = ResourceAccessRules.Decide(
            ProjectRequest(ResourceOperation.ProjectRead, ProjectResponsibility.ProjectManager, isActiveMember: false));

        Assert.False(decision.IsAllowed);
        Assert.Equal(ErrorType.NotFound, decision.Error!.Type);
    }

    [Fact]
    public void Decide_denies_an_unauthenticated_actor_with_unauthorized()
    {
        var decision = ResourceAccessRules.Decide(
            ProjectRequest(ResourceOperation.ProjectRead, ProjectResponsibility.ProjectManager, actorId: Guid.Empty));

        Assert.False(decision.IsAllowed);
        Assert.Equal(ErrorType.Unauthorized, decision.Error!.Type);
        Assert.Equal("auth.unauthorized", decision.Error.Code);
    }

    [Fact]
    public void Decide_hides_an_empty_project_id_with_not_found()
    {
        var decision = ResourceAccessRules.Decide(
            ProjectRequest(ResourceOperation.ProjectRead, ProjectResponsibility.ProjectManager, projectId: Guid.Empty));

        Assert.Equal(ErrorType.NotFound, decision.Error!.Type);
        Assert.Equal("project.not_found", decision.Error.Code);
    }

    [Theory]
    [InlineData((ProjectResponsibility)0)]
    [InlineData((ProjectResponsibility)99)]
    public void Decide_treats_an_undefined_responsibility_as_out_of_scope(ProjectResponsibility responsibility)
    {
        var decision = ResourceAccessRules.Decide(
            ProjectRequest(ResourceOperation.ProjectRead, responsibility));

        Assert.False(decision.IsAllowed);
        Assert.Equal(ErrorType.NotFound, decision.Error!.Type);
    }

    [Theory]
    [InlineData(ResourceOperation.TaskRead)]
    [InlineData(ResourceOperation.TaskCreate)]
    [InlineData(ResourceOperation.TaskUpdate)]
    public void Decide_denies_a_task_operation_against_a_project_resource(ResourceOperation operation)
    {
        var decision = ResourceAccessRules.Decide(
            ProjectRequest(operation, ProjectResponsibility.ProjectManager));

        Assert.False(decision.IsAllowed);
        Assert.Equal(ErrorType.Forbidden, decision.Error!.Type);
    }

    [Theory]
    [InlineData(ResourceOperation.ProjectRead)]
    [InlineData(ResourceOperation.ProjectUpdate)]
    [InlineData(ResourceOperation.MemberList)]
    public void Decide_denies_a_project_operation_against_a_task_resource(ResourceOperation operation)
    {
        var decision = ResourceAccessRules.Decide(
            TaskRequest(operation, ProjectResponsibility.ProjectManager, ActorId));

        Assert.False(decision.IsAllowed);
        Assert.Equal(ErrorType.Forbidden, decision.Error!.Type);
    }
}
