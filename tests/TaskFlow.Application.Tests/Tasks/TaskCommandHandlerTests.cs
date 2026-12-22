using Moq;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Authorization;
using TaskFlow.Application.Common;
using TaskFlow.Application.Rbac;
using TaskFlow.Application.Tasks.Commands.AssignTask;
using TaskFlow.Application.Tasks.Commands.ChangeTaskStatus;
using TaskFlow.Application.Tasks.Commands.CreateTask;
using TaskFlow.Application.Tasks.Commands.ReopenTask;
using TaskFlow.Application.Tasks.Commands.UpdateTask;
using TaskFlow.Domain.Projects;
using TaskFlow.Domain.Tasks;

namespace TaskFlow.Application.Tests.Tasks;

public class TaskCommandHandlerTests
{
    private static readonly DateTimeOffset Now = new(2025, 5, 6, 7, 8, 9, TimeSpan.Zero);
    private static readonly byte[] Version = [1, 2, 3];
    private static readonly Guid ActorId = Guid.NewGuid();
    private static readonly Guid OtherUserId = Guid.NewGuid();
    private static readonly Guid ProjectId = Guid.NewGuid();
    private static readonly Guid TaskId = Guid.NewGuid();

    private readonly Mock<ITaskRepository> _tasks = new(MockBehavior.Strict);
    private readonly Mock<IProjectMemberRepository> _members = new(MockBehavior.Strict);
    private readonly Mock<IResourceAccess> _resourceAccess = new(MockBehavior.Strict);
    private readonly Mock<IPermissionService> _permissions = new(MockBehavior.Strict);
    private readonly Mock<ICurrentUser> _currentUser = new(MockBehavior.Strict);
    private readonly Mock<IUnitOfWork> _unitOfWork = new(MockBehavior.Strict);
    private readonly Mock<IDatabaseLock> _databaseLock = new(MockBehavior.Strict);
    private readonly Mock<TimeProvider> _timeProvider = new(MockBehavior.Strict);

    public TaskCommandHandlerTests()
    {
        _currentUser.SetupGet(user => user.IsAuthenticated).Returns(true);
        _currentUser.SetupGet(user => user.UserId).Returns(ActorId);
        _unitOfWork
            .Setup(unitOfWork => unitOfWork.BeginTransactionAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _databaseLock
            .Setup(lockService => lockService.AcquireAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _timeProvider.Setup(provider => provider.GetUtcNow()).Returns(Now);
    }

    private CreateTaskCommandHandler CreateTaskSut() => new(
        _tasks.Object,
        _members.Object,
        _resourceAccess.Object,
        _permissions.Object,
        _currentUser.Object,
        _unitOfWork.Object,
        _databaseLock.Object,
        _timeProvider.Object);

    private UpdateTaskCommandHandler UpdateTaskSut() => new(
        _tasks.Object,
        _members.Object,
        _resourceAccess.Object,
        _currentUser.Object,
        _unitOfWork.Object,
        _databaseLock.Object,
        _timeProvider.Object);

    private ChangeTaskStatusCommandHandler ChangeStatusSut() => new(
        _tasks.Object,
        _members.Object,
        _resourceAccess.Object,
        _currentUser.Object,
        _unitOfWork.Object,
        _databaseLock.Object,
        _timeProvider.Object);

    private AssignTaskCommandHandler AssignSut() => new(
        _tasks.Object,
        _members.Object,
        _resourceAccess.Object,
        _currentUser.Object,
        _unitOfWork.Object,
        _databaseLock.Object,
        _timeProvider.Object);

    private ReopenTaskCommandHandler ReopenSut() => new(
        _tasks.Object,
        _members.Object,
        _resourceAccess.Object,
        _currentUser.Object,
        _unitOfWork.Object,
        _databaseLock.Object,
        _timeProvider.Object);

    private static ProjectMember Membership(Guid userId, ProjectResponsibility responsibility, bool isActive = true)
    {
        var member = ProjectMember.Create(ProjectId, userId, responsibility, Now);
        if (!isActive)
        {
            member.Deactivate();
        }

        return member;
    }

    private void AllowResourceAccess() =>
        _resourceAccess
            .Setup(access => access.AuthorizeAsync(It.IsAny<ResourceAccessRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ResourceAccessDecision.Allowed());

    private void DenyResourceAccess(Error error) =>
        _resourceAccess
            .Setup(access => access.AuthorizeAsync(It.IsAny<ResourceAccessRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ResourceAccessDecision.Denied(error));

    private TaskItem SeedTask(Guid assigneeId, TaskItemStatus status = TaskItemStatus.Todo)
    {
        var task = TaskItem.Create(TaskId, ProjectId, "Task", null, OtherUserId, assigneeId, null, Now);
        if (status is TaskItemStatus.InProgress or TaskItemStatus.Done)
        {
            task.ChangeStatus(TaskItemStatus.InProgress, Now);
        }

        if (status == TaskItemStatus.Done)
        {
            task.ChangeStatus(TaskItemStatus.Done, Now);
        }

        _tasks
            .Setup(tasks => tasks.FindAsync(ProjectId, TaskId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(task);
        return task;
    }

    [Fact]
    public async Task ChangeStatus_lets_an_employee_transition_their_own_task()
    {
        var task = SeedTask(ActorId);
        _members
            .Setup(members => members.FindAsync(ProjectId, ActorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Membership(ActorId, ProjectResponsibility.Employee));
        AllowResourceAccess();
        _tasks.Setup(tasks => tasks.SetExpectedRowVersion(task, Version));

        var result = await ChangeStatusSut().Handle(
            new ChangeTaskStatusCommand(ProjectId, TaskId, "InProgress", Version),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(TaskItemStatus.InProgress, task.Status);
        _tasks.Verify(tasks => tasks.SetExpectedRowVersion(task, Version), Times.Once);
    }

    [Fact]
    public async Task ChangeStatus_rejects_an_employee_on_a_colleagues_task_without_touching_it()
    {
        var task = SeedTask(OtherUserId);
        _members
            .Setup(members => members.FindAsync(ProjectId, ActorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Membership(ActorId, ProjectResponsibility.Employee));
        DenyResourceAccess(Error.Forbidden("resource.forbidden", "forbidden"));

        var result = await ChangeStatusSut().Handle(
            new ChangeTaskStatusCommand(ProjectId, TaskId, "InProgress", Version),
            CancellationToken.None);

        Assert.Equal(ErrorType.Forbidden, result.Error!.Type);
        Assert.Equal(TaskItemStatus.Todo, task.Status);
        _tasks.Verify(tasks => tasks.SetExpectedRowVersion(It.IsAny<TaskItem>(), It.IsAny<byte[]>()), Times.Never);
    }

    [Fact]
    public async Task ChangeStatus_hides_a_task_from_a_non_member_with_not_found()
    {
        var task = SeedTask(OtherUserId);
        _members
            .Setup(members => members.FindAsync(ProjectId, ActorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((ProjectMember?)null);
        DenyResourceAccess(Error.NotFound("task.not_found", "not found"));

        var result = await ChangeStatusSut().Handle(
            new ChangeTaskStatusCommand(ProjectId, TaskId, "InProgress", Version),
            CancellationToken.None);

        Assert.Equal(ErrorType.NotFound, result.Error!.Type);
        Assert.Equal(TaskItemStatus.Todo, task.Status);
    }

    [Fact]
    public async Task ChangeStatus_requires_if_match_before_reading_the_task()
    {
        var result = await ChangeStatusSut().Handle(
            new ChangeTaskStatusCommand(ProjectId, TaskId, "InProgress", null),
            CancellationToken.None);

        Assert.Equal(ErrorType.PreconditionRequired, result.Error!.Type);
        Assert.Equal("task.if_match.required", result.Error.Code);
        _tasks.VerifyNoOtherCalls();
        _members.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("1")]
    [InlineData("2")]
    [InlineData("Unknown")]
    [InlineData("")]
    [InlineData(null)]
    public async Task ChangeStatus_rejects_an_invalid_status_name(string? status)
    {
        var result = await ChangeStatusSut().Handle(
            new ChangeTaskStatusCommand(ProjectId, TaskId, status, Version),
            CancellationToken.None);

        Assert.Equal(ErrorType.Validation, result.Error!.Type);
        Assert.Equal("task.status.invalid", result.Error.Code);
        _tasks.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ChangeStatus_maps_an_invalid_transition_to_conflict()
    {
        var task = SeedTask(ActorId);
        _members
            .Setup(members => members.FindAsync(ProjectId, ActorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Membership(ActorId, ProjectResponsibility.Employee));
        AllowResourceAccess();

        var result = await ChangeStatusSut().Handle(
            new ChangeTaskStatusCommand(ProjectId, TaskId, "Done", Version),
            CancellationToken.None);

        Assert.Equal(ErrorType.Conflict, result.Error!.Type);
        Assert.Equal("task.status.transition_invalid", result.Error.Code);
        Assert.Equal(TaskItemStatus.Todo, task.Status);
        _tasks.Verify(tasks => tasks.SetExpectedRowVersion(It.IsAny<TaskItem>(), It.IsAny<byte[]>()), Times.Never);
    }

    [Fact]
    public async Task ChangeStatus_returns_not_found_when_the_task_is_not_in_the_project()
    {
        _tasks
            .Setup(tasks => tasks.FindAsync(ProjectId, TaskId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((TaskItem?)null);

        var result = await ChangeStatusSut().Handle(
            new ChangeTaskStatusCommand(ProjectId, TaskId, "InProgress", Version),
            CancellationToken.None);

        Assert.Equal(ErrorType.NotFound, result.Error!.Type);
        Assert.Equal("task.not_found", result.Error.Code);
        _members.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task UpdateTask_forbids_an_employee_even_on_their_own_task()
    {
        var task = SeedTask(ActorId);
        _members
            .Setup(members => members.FindAsync(ProjectId, ActorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Membership(ActorId, ProjectResponsibility.Employee));
        DenyResourceAccess(Error.Forbidden("resource.forbidden", "forbidden"));

        var result = await UpdateTaskSut().Handle(
            new UpdateTaskCommand(ProjectId, TaskId, "Renamed", null, null, Version),
            CancellationToken.None);

        Assert.Equal(ErrorType.Forbidden, result.Error!.Type);
        Assert.Equal("Task", task.Title);
        _tasks.Verify(tasks => tasks.SetExpectedRowVersion(It.IsAny<TaskItem>(), It.IsAny<byte[]>()), Times.Never);
    }

    [Fact]
    public async Task UpdateTask_lets_a_manager_replace_the_details()
    {
        var task = SeedTask(ActorId);
        _members
            .Setup(members => members.FindAsync(ProjectId, ActorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Membership(ActorId, ProjectResponsibility.ProjectManager));
        AllowResourceAccess();
        _tasks.Setup(tasks => tasks.SetExpectedRowVersion(task, Version));

        var result = await UpdateTaskSut().Handle(
            new UpdateTaskCommand(ProjectId, TaskId, " Renamed ", "body", null, Version),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal("Renamed", task.Title);
        Assert.Equal("body", task.Description);
    }

    [Fact]
    public async Task AssignTask_assigns_an_active_member()
    {
        var task = SeedTask(ActorId);
        _members
            .Setup(members => members.FindAsync(ProjectId, ActorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Membership(ActorId, ProjectResponsibility.ProjectManager));
        AllowResourceAccess();
        _members
            .Setup(members => members.FindAsync(ProjectId, OtherUserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Membership(OtherUserId, ProjectResponsibility.Employee));
        _tasks.Setup(tasks => tasks.SetExpectedRowVersion(task, Version));

        var result = await AssignSut().Handle(
            new AssignTaskCommand(ProjectId, TaskId, OtherUserId, Version),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(OtherUserId, task.AssigneeId);
    }

    [Fact]
    public async Task AssignTask_rejects_an_inactive_assignee_with_conflict()
    {
        var task = SeedTask(ActorId);
        _members
            .Setup(members => members.FindAsync(ProjectId, ActorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Membership(ActorId, ProjectResponsibility.ProjectManager));
        AllowResourceAccess();
        _members
            .Setup(members => members.FindAsync(ProjectId, OtherUserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Membership(OtherUserId, ProjectResponsibility.Employee, isActive: false));

        var result = await AssignSut().Handle(
            new AssignTaskCommand(ProjectId, TaskId, OtherUserId, Version),
            CancellationToken.None);

        Assert.Equal(ErrorType.Conflict, result.Error!.Type);
        Assert.Equal("task.assignee.inactive", result.Error.Code);
        Assert.Equal(ActorId, task.AssigneeId);
    }

    [Fact]
    public async Task AssignTask_rejects_a_user_who_is_not_a_member_of_the_project()
    {
        var task = SeedTask(ActorId);
        _members
            .Setup(members => members.FindAsync(ProjectId, ActorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Membership(ActorId, ProjectResponsibility.ProjectManager));
        AllowResourceAccess();
        _members
            .Setup(members => members.FindAsync(ProjectId, OtherUserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((ProjectMember?)null);

        var result = await AssignSut().Handle(
            new AssignTaskCommand(ProjectId, TaskId, OtherUserId, Version),
            CancellationToken.None);

        Assert.Equal(ErrorType.Validation, result.Error!.Type);
        Assert.Equal("task.assignee.not_member", result.Error.Code);
        Assert.Equal(ActorId, task.AssigneeId);
    }

    [Fact]
    public async Task AssignTask_rejects_an_empty_assignee_id()
    {
        var result = await AssignSut().Handle(
            new AssignTaskCommand(ProjectId, TaskId, Guid.Empty, Version),
            CancellationToken.None);

        Assert.Equal(ErrorType.Validation, result.Error!.Type);
        Assert.Equal("task.assignee.empty", result.Error.Code);
        _tasks.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ReopenTask_reopens_a_done_task_with_a_reason()
    {
        var task = SeedTask(ActorId, TaskItemStatus.Done);
        _members
            .Setup(members => members.FindAsync(ProjectId, ActorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Membership(ActorId, ProjectResponsibility.ProjectManager));
        AllowResourceAccess();
        _tasks.Setup(tasks => tasks.SetExpectedRowVersion(task, Version));

        var result = await ReopenSut().Handle(
            new ReopenTaskCommand(ProjectId, TaskId, "Regression", Version),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(TaskItemStatus.Todo, task.Status);
        Assert.Equal("Regression", task.LastReopenReason);
    }

    [Fact]
    public async Task ReopenTask_requires_a_reason()
    {
        var task = SeedTask(ActorId, TaskItemStatus.Done);
        _members
            .Setup(members => members.FindAsync(ProjectId, ActorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Membership(ActorId, ProjectResponsibility.ProjectManager));
        AllowResourceAccess();

        var result = await ReopenSut().Handle(
            new ReopenTaskCommand(ProjectId, TaskId, "   ", Version),
            CancellationToken.None);

        Assert.Equal(ErrorType.Validation, result.Error!.Type);
        Assert.Equal("task.reopen.reason_required", result.Error.Code);
        Assert.Equal(TaskItemStatus.Done, task.Status);
    }

    [Fact]
    public async Task ReopenTask_clears_an_inactive_assignee()
    {
        var task = SeedTask(OtherUserId, TaskItemStatus.Done);
        _members
            .Setup(members => members.FindAsync(ProjectId, ActorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Membership(ActorId, ProjectResponsibility.ProjectManager));
        AllowResourceAccess();
        _members
            .Setup(members => members.FindAsync(ProjectId, OtherUserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Membership(OtherUserId, ProjectResponsibility.Employee, isActive: false));
        _tasks.Setup(tasks => tasks.SetExpectedRowVersion(task, Version));

        var result = await ReopenSut().Handle(
            new ReopenTaskCommand(ProjectId, TaskId, "Regression", Version),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(TaskItemStatus.Todo, task.Status);
        Assert.Null(task.AssigneeId);
    }

    [Fact]
    public async Task CreateTask_sets_the_creator_from_the_actor_and_adds_the_task()
    {
        _members
            .Setup(members => members.FindAsync(ProjectId, ActorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Membership(ActorId, ProjectResponsibility.ProjectManager));
        AllowResourceAccess();
        TaskItem? added = null;
        _tasks
            .Setup(tasks => tasks.Add(It.IsAny<TaskItem>()))
            .Callback<TaskItem>(task => added = task);

        var result = await CreateTaskSut().Handle(
            new CreateTaskCommand(ProjectId, "New task", null, null, null),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        var task = Assert.IsType<TaskItem>(added);
        Assert.Equal(result.Value, task.Id);
        Assert.Equal(ActorId, task.CreatedBy);
        Assert.Null(task.AssigneeId);
    }

    [Fact]
    public async Task CreateTask_with_an_assignee_requires_the_assign_capability_and_an_active_member()
    {
        _members
            .Setup(members => members.FindAsync(ProjectId, ActorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Membership(ActorId, ProjectResponsibility.ProjectManager));
        AllowResourceAccess();
        _permissions
            .Setup(permissions => permissions.EvaluateCurrentActorAsync(PermissionCodes.TasksAssign, It.IsAny<CancellationToken>()))
            .ReturnsAsync(PermissionDecision.Denied(Error.Forbidden("rbac.forbidden", "missing capability")));

        var result = await CreateTaskSut().Handle(
            new CreateTaskCommand(ProjectId, "New task", null, OtherUserId, null),
            CancellationToken.None);

        Assert.Equal(ErrorType.Forbidden, result.Error!.Type);
        _tasks.Verify(tasks => tasks.Add(It.IsAny<TaskItem>()), Times.Never);
    }

    [Fact]
    public async Task CreateTask_rejects_an_inactive_assignee_with_conflict()
    {
        _members
            .Setup(members => members.FindAsync(ProjectId, ActorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Membership(ActorId, ProjectResponsibility.ProjectManager));
        AllowResourceAccess();
        _permissions
            .Setup(permissions => permissions.EvaluateCurrentActorAsync(PermissionCodes.TasksAssign, It.IsAny<CancellationToken>()))
            .ReturnsAsync(PermissionDecision.Allowed());
        _members
            .Setup(members => members.FindAsync(ProjectId, OtherUserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Membership(OtherUserId, ProjectResponsibility.Employee, isActive: false));

        var result = await CreateTaskSut().Handle(
            new CreateTaskCommand(ProjectId, "New task", null, OtherUserId, null),
            CancellationToken.None);

        Assert.Equal(ErrorType.Conflict, result.Error!.Type);
        Assert.Equal("task.assignee.inactive", result.Error.Code);
        _tasks.Verify(tasks => tasks.Add(It.IsAny<TaskItem>()), Times.Never);
    }

    [Fact]
    public async Task CreateTask_forbids_an_employee_who_cannot_create_tasks()
    {
        _members
            .Setup(members => members.FindAsync(ProjectId, ActorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Membership(ActorId, ProjectResponsibility.Employee));
        DenyResourceAccess(Error.Forbidden("resource.forbidden", "forbidden"));

        var result = await CreateTaskSut().Handle(
            new CreateTaskCommand(ProjectId, "New task", null, null, null),
            CancellationToken.None);

        Assert.Equal(ErrorType.Forbidden, result.Error!.Type);
        _tasks.Verify(tasks => tasks.Add(It.IsAny<TaskItem>()), Times.Never);
    }
}
