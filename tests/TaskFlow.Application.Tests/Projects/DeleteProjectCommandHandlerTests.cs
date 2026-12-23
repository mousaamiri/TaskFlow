using Moq;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Authorization;
using TaskFlow.Application.Common;
using TaskFlow.Application.Projects.Commands.DeleteProject;
using TaskFlow.Domain.Projects;

namespace TaskFlow.Application.Tests.Projects;

public class DeleteProjectCommandHandlerTests
{
    private static readonly DateTimeOffset Now = new(2025, 5, 6, 7, 8, 9, TimeSpan.Zero);
    private static readonly byte[] Version = [1, 2, 3];
    private static readonly Guid ActorId = Guid.NewGuid();

    private readonly Mock<IProjectRepository> _repository = new(MockBehavior.Strict);
    private readonly Mock<IProjectMemberRepository> _members = new(MockBehavior.Strict);
    private readonly Mock<ITaskRepository> _tasks = new(MockBehavior.Strict);
    private readonly Mock<IResourceAccess> _resourceAccess = new(MockBehavior.Strict);
    private readonly Mock<ICurrentUser> _currentUser = new(MockBehavior.Strict);
    private readonly Mock<IUnitOfWork> _unitOfWork = new(MockBehavior.Strict);
    private readonly Mock<IDatabaseLock> _databaseLock = new(MockBehavior.Strict);
    private readonly Mock<IAccessVersionService> _accessVersions = new(MockBehavior.Strict);

    public DeleteProjectCommandHandlerTests()
    {
        _currentUser.SetupGet(user => user.IsAuthenticated).Returns(true);
        _currentUser.SetupGet(user => user.UserId).Returns(ActorId);
        _unitOfWork
            .Setup(unitOfWork => unitOfWork.BeginTransactionAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _databaseLock
            .Setup(lockService => lockService.AcquireAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
    }

    private DeleteProjectCommandHandler CreateSut() => new(
        _repository.Object,
        _members.Object,
        _tasks.Object,
        _resourceAccess.Object,
        _currentUser.Object,
        _unitOfWork.Object,
        _databaseLock.Object,
        _accessVersions.Object);

    private void AllowManager(Guid id)
    {
        _members
            .Setup(members => members.FindAsync(id, ActorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ProjectMember.Create(id, ActorId, ProjectResponsibility.ProjectManager, Now));
        _resourceAccess
            .Setup(access => access.AuthorizeAsync(It.IsAny<ResourceAccessRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ResourceAccessDecision.Allowed());
    }

    [Fact]
    public async Task Handle_stamps_the_expected_version_and_removes_the_project()
    {
        var id = Guid.NewGuid();
        var project = Project.Create(id, "Old", null, Now);
        _repository
            .Setup(repository => repository.GetByIdAsync(id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(project);
        AllowManager(id);
        _tasks
            .Setup(tasks => tasks.AnyForProjectAsync(id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        _repository.Setup(repository => repository.SetExpectedRowVersion(project, Version));
        _repository.Setup(repository => repository.Remove(project));
        _accessVersions
            .Setup(accessVersions => accessVersions.IncrementActiveProjectMembersAsync(id, It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var result = await CreateSut().Handle(new DeleteProjectCommand(id, Version), CancellationToken.None);

        Assert.True(result.IsSuccess);
        _repository.Verify(repository => repository.SetExpectedRowVersion(project, Version), Times.Once);
        _repository.Verify(repository => repository.Remove(project), Times.Once);
        _accessVersions.Verify(
            accessVersions => accessVersions.IncrementActiveProjectMembersAsync(id, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_rejects_a_project_that_still_has_tasks_with_conflict_and_does_not_remove_it()
    {
        var id = Guid.NewGuid();
        var project = Project.Create(id, "Old", null, Now);
        _repository
            .Setup(repository => repository.GetByIdAsync(id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(project);
        AllowManager(id);
        _tasks
            .Setup(tasks => tasks.AnyForProjectAsync(id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var result = await CreateSut().Handle(new DeleteProjectCommand(id, Version), CancellationToken.None);

        Assert.Equal(ErrorType.Conflict, result.Error!.Type);
        Assert.Equal("project.has_tasks", result.Error.Code);
        _repository.Verify(repository => repository.Remove(It.IsAny<Project>()), Times.Never);
        _accessVersions.Verify(
            accessVersions => accessVersions.IncrementActiveProjectMembersAsync(
                It.IsAny<Guid>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Handle_rejects_a_non_manager_without_removing_the_project()
    {
        var id = Guid.NewGuid();
        var project = Project.Create(id, "Old", null, Now);
        _repository
            .Setup(repository => repository.GetByIdAsync(id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(project);
        _members
            .Setup(members => members.FindAsync(id, ActorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ProjectMember.Create(id, ActorId, ProjectResponsibility.TeamLeader, Now));
        _resourceAccess
            .Setup(access => access.AuthorizeAsync(It.IsAny<ResourceAccessRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ResourceAccessDecision.Denied(Error.Forbidden("resource.forbidden", "forbidden")));

        var result = await CreateSut().Handle(new DeleteProjectCommand(id, Version), CancellationToken.None);

        Assert.Equal(ErrorType.Forbidden, result.Error!.Type);
        _repository.Verify(repository => repository.Remove(It.IsAny<Project>()), Times.Never);
        _tasks.Verify(tasks => tasks.AnyForProjectAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        _accessVersions.Verify(
            accessVersions => accessVersions.IncrementActiveProjectMembersAsync(
                It.IsAny<Guid>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Handle_of_a_missing_project_reports_not_found_without_touching_the_repository()
    {
        var id = Guid.NewGuid();
        _repository
            .Setup(repository => repository.GetByIdAsync(id, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Project?)null);

        var result = await CreateSut().Handle(new DeleteProjectCommand(id, Version), CancellationToken.None);

        Assert.Equal(ErrorType.NotFound, result.Error!.Type);
        Assert.Equal("project.not_found", result.Error.Code);
        _repository.Verify(repository => repository.GetByIdAsync(id, It.IsAny<CancellationToken>()), Times.Once);
        _accessVersions.Verify(
            accessVersions => accessVersions.IncrementActiveProjectMembersAsync(
                It.IsAny<Guid>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Handle_requires_the_row_version_even_when_the_validation_behavior_is_skipped(bool empty)
    {
        var result = await CreateSut().Handle(
            new DeleteProjectCommand(Guid.NewGuid(), empty ? [] : null),
            CancellationToken.None);

        Assert.Equal(ErrorType.PreconditionRequired, result.Error!.Type);
        Assert.Equal("project.if_match.required", result.Error.Code);
        _repository.VerifyNoOtherCalls();
    }
}
