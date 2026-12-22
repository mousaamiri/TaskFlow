using Moq;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Authorization;
using TaskFlow.Application.Common;
using TaskFlow.Application.Contracts;
using TaskFlow.Application.Tasks.Queries.GetMyTasks;
using TaskFlow.Application.Tasks.Queries.GetProjectTasks;
using TaskFlow.Application.Tasks.Queries.GetTaskById;
using TaskFlow.Domain.Projects;
using TaskFlow.Domain.Tasks;

namespace TaskFlow.Application.Tests.Tasks;

public class TaskQueryHandlerTests
{
    private static readonly Guid ActorId = Guid.NewGuid();
    private static readonly Guid OtherUserId = Guid.NewGuid();
    private static readonly Guid ProjectId = Guid.NewGuid();
    private static readonly Guid TaskId = Guid.NewGuid();

    private readonly Mock<ITaskReader> _reader = new(MockBehavior.Strict);
    private readonly Mock<IProjectAccessReader> _accessReader = new(MockBehavior.Strict);
    private readonly Mock<IResourceAccess> _resourceAccess = new(MockBehavior.Strict);
    private readonly Mock<ICurrentUser> _currentUser = new(MockBehavior.Strict);

    public TaskQueryHandlerTests()
    {
        _currentUser.SetupGet(user => user.IsAuthenticated).Returns(true);
        _currentUser.SetupGet(user => user.UserId).Returns(ActorId);
    }

    private GetTaskByIdQueryHandler GetByIdSut() =>
        new(_reader.Object, _accessReader.Object, _resourceAccess.Object, _currentUser.Object);

    private GetProjectTasksQueryHandler ListSut() =>
        new(_reader.Object, _accessReader.Object, _resourceAccess.Object, _currentUser.Object);

    private GetMyTasksQueryHandler MyTasksSut() => new(_reader.Object, _currentUser.Object);

    private static TaskDto Dto(Guid assigneeId) => new(
        TaskId,
        ProjectId,
        "Task",
        null,
        TaskItemStatus.Todo,
        assigneeId,
        OtherUserId,
        null,
        DateTimeOffset.UnixEpoch,
        DateTimeOffset.UnixEpoch,
        null,
        null,
        [1, 2, 3]);

    [Fact]
    public async Task GetTaskById_returns_the_task_for_an_employee_who_is_the_assignee()
    {
        var dto = Dto(ActorId);
        _reader
            .Setup(reader => reader.GetByIdAsync(ProjectId, TaskId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(dto);
        _accessReader
            .Setup(reader => reader.FindMembershipAsync(ProjectId, ActorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProjectMembershipInfo(ProjectId, ActorId, ProjectResponsibility.Employee, true));
        _resourceAccess
            .Setup(access => access.AuthorizeAsync(It.IsAny<ResourceAccessRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ResourceAccessDecision.Allowed());

        var result = await GetByIdSut().Handle(new GetTaskByIdQuery(ProjectId, TaskId), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(dto, result.Value);
    }

    [Fact]
    public async Task GetTaskById_hides_a_colleagues_task_from_an_employee_without_returning_its_content()
    {
        _reader
            .Setup(reader => reader.GetByIdAsync(ProjectId, TaskId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Dto(OtherUserId));
        _accessReader
            .Setup(reader => reader.FindMembershipAsync(ProjectId, ActorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProjectMembershipInfo(ProjectId, ActorId, ProjectResponsibility.Employee, true));
        _resourceAccess
            .Setup(access => access.AuthorizeAsync(It.IsAny<ResourceAccessRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ResourceAccessDecision.Denied(Error.NotFound("task.not_found", "not found")));

        var result = await GetByIdSut().Handle(new GetTaskByIdQuery(ProjectId, TaskId), CancellationToken.None);

        Assert.Equal(ErrorType.NotFound, result.Error!.Type);
        Assert.Equal("task.not_found", result.Error.Code);
    }

    [Fact]
    public async Task GetTaskById_returns_not_found_when_the_task_is_not_in_the_project()
    {
        _reader
            .Setup(reader => reader.GetByIdAsync(ProjectId, TaskId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((TaskDto?)null);

        var result = await GetByIdSut().Handle(new GetTaskByIdQuery(ProjectId, TaskId), CancellationToken.None);

        Assert.Equal(ErrorType.NotFound, result.Error!.Type);
        Assert.Equal("task.not_found", result.Error.Code);
        _accessReader.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task GetProjectTasks_passes_the_employee_scope_to_the_reader()
    {
        _accessReader
            .Setup(reader => reader.FindMembershipAsync(ProjectId, ActorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProjectMembershipInfo(ProjectId, ActorId, ProjectResponsibility.Employee, true));
        _resourceAccess
            .Setup(access => access.AuthorizeAsync(It.IsAny<ResourceAccessRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ResourceAccessDecision.Allowed());
        _reader
            .Setup(reader => reader.ListAsync(
                ProjectId,
                ActorId,
                0,
                GetProjectTasksQuery.DefaultPageSize,
                null,
                null,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PagedResult<TaskDto>([], 0, GetProjectTasksQuery.DefaultPageSize, 0));

        var result = await ListSut().Handle(
            new GetProjectTasksQuery(ProjectId, null, null),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        _reader.Verify(
            reader => reader.ListAsync(
                ProjectId,
                ActorId,
                0,
                GetProjectTasksQuery.DefaultPageSize,
                null,
                null,
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task GetProjectTasks_hides_a_project_from_a_non_member_before_reading_tasks()
    {
        _accessReader
            .Setup(reader => reader.FindMembershipAsync(ProjectId, ActorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((ProjectMembershipInfo?)null);
        _resourceAccess
            .Setup(access => access.AuthorizeAsync(It.IsAny<ResourceAccessRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ResourceAccessDecision.Denied(Error.NotFound("project.not_found", "not found")));

        var result = await ListSut().Handle(
            new GetProjectTasksQuery(ProjectId, null, null),
            CancellationToken.None);

        Assert.Equal(ErrorType.NotFound, result.Error!.Type);
        _reader.Verify(
            reader => reader.ListAsync(
                It.IsAny<Guid>(),
                It.IsAny<Guid>(),
                It.IsAny<int>(),
                It.IsAny<int>(),
                It.IsAny<string?>(),
                It.IsAny<TaskItemStatus?>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task GetProjectTasks_rejects_an_invalid_status_filter()
    {
        _accessReader
            .Setup(reader => reader.FindMembershipAsync(ProjectId, ActorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProjectMembershipInfo(ProjectId, ActorId, ProjectResponsibility.ProjectManager, true));
        _resourceAccess
            .Setup(access => access.AuthorizeAsync(It.IsAny<ResourceAccessRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ResourceAccessDecision.Allowed());

        var result = await ListSut().Handle(
            new GetProjectTasksQuery(ProjectId, null, null, Status: "1"),
            CancellationToken.None);

        Assert.Equal(ErrorType.Validation, result.Error!.Type);
        Assert.Equal("task.status.invalid", result.Error.Code);
    }

    [Fact]
    public async Task GetMyTasks_forwards_the_actor_and_filters_to_the_reader()
    {
        _reader
            .Setup(reader => reader.ListMyTasksAsync(
                ActorId,
                0,
                GetMyTasksQuery.DefaultPageSize,
                "urgent",
                TaskItemStatus.InProgress,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PagedResult<TaskDto>([], 0, GetMyTasksQuery.DefaultPageSize, 0));

        var result = await MyTasksSut().Handle(
            new GetMyTasksQuery(null, null, "urgent", "InProgress"),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        _reader.Verify(
            reader => reader.ListMyTasksAsync(
                ActorId,
                0,
                GetMyTasksQuery.DefaultPageSize,
                "urgent",
                TaskItemStatus.InProgress,
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task GetMyTasks_without_an_authenticated_actor_is_unauthorized_and_reads_nothing()
    {
        var anonymous = new Mock<ICurrentUser>(MockBehavior.Strict);
        anonymous.SetupGet(user => user.IsAuthenticated).Returns(false);
        anonymous.SetupGet(user => user.UserId).Returns((Guid?)null);
        var sut = new GetMyTasksQueryHandler(_reader.Object, anonymous.Object);

        var result = await sut.Handle(new GetMyTasksQuery(null, null), CancellationToken.None);

        Assert.Equal(ErrorType.Unauthorized, result.Error!.Type);
        _reader.Verify(
            reader => reader.ListMyTasksAsync(
                It.IsAny<Guid>(),
                It.IsAny<int>(),
                It.IsAny<int>(),
                It.IsAny<string?>(),
                It.IsAny<TaskItemStatus?>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }
}
