using Moq;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Common;
using TaskFlow.Application.Projects.Commands.CreateProject;
using TaskFlow.Domain.Projects;

namespace TaskFlow.Application.Tests.Projects;

public class CreateProjectCommandHandlerTests
{
    private static readonly DateTimeOffset Now = new(2025, 5, 6, 7, 8, 9, TimeSpan.Zero);
    private static readonly Guid ActorId = Guid.NewGuid();

    private readonly Mock<IProjectRepository> _repository = new(MockBehavior.Strict);
    private readonly Mock<IProjectMemberRepository> _members = new(MockBehavior.Strict);
    private readonly Mock<ICurrentUser> _currentUser = new(MockBehavior.Strict);
    private readonly Mock<IUnitOfWork> _unitOfWork = new(MockBehavior.Strict);
    private readonly Mock<IAccessVersionService> _accessVersions = new(MockBehavior.Strict);
    private readonly Mock<TimeProvider> _timeProvider = new(MockBehavior.Strict);

    public CreateProjectCommandHandlerTests()
    {
        _unitOfWork
            .Setup(unitOfWork => unitOfWork.BeginTransactionAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _timeProvider.Setup(provider => provider.GetUtcNow()).Returns(Now);
        _currentUser.SetupGet(user => user.IsAuthenticated).Returns(true);
        _currentUser.SetupGet(user => user.UserId).Returns(ActorId);
    }

    private CreateProjectCommandHandler CreateSut() =>
        new(
            _repository.Object,
            _members.Object,
            _currentUser.Object,
            _unitOfWork.Object,
            _accessVersions.Object,
            _timeProvider.Object);

    [Fact]
    public async Task Handle_adds_a_project_with_the_server_supplied_id_and_time()
    {
        Project? added = null;
        _repository
            .Setup(repository => repository.Add(It.IsAny<Project>()))
            .Callback<Project>(project => added = project);
        ProjectMember? addedMember = null;
        _members
            .Setup(members => members.Add(It.IsAny<ProjectMember>()))
            .Callback<ProjectMember>(member => addedMember = member);
        _accessVersions
            .Setup(accessVersions => accessVersions.IncrementAsync(ActorId, It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var result = await CreateSut().Handle(
            new CreateProjectCommand(" Migration ", "Pilot"),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        var project = Assert.IsType<Project>(added);
        Assert.Equal(result.Value, project.Id);
        Assert.NotEqual(Guid.Empty, project.Id);
        Assert.Equal("Migration", project.Name.Value);
        Assert.Equal("Pilot", project.Description);
        Assert.Equal(Now, project.CreatedAtUtc);
        _repository.Verify(repository => repository.Add(It.IsAny<Project>()), Times.Once);

        var member = Assert.IsType<ProjectMember>(addedMember);
        Assert.Equal(project.Id, member.ProjectId);
        Assert.Equal(ActorId, member.UserId);
        Assert.Equal(ProjectResponsibility.ProjectManager, member.Responsibility);
        Assert.True(member.IsActive);
        Assert.Equal(Now, member.JoinedAtUtc);
        _members.Verify(members => members.Add(It.IsAny<ProjectMember>()), Times.Once);
        _unitOfWork.Verify(
            unitOfWork => unitOfWork.BeginTransactionAsync(It.IsAny<CancellationToken>()),
            Times.Once);
        _accessVersions.Verify(
            accessVersions => accessVersions.IncrementAsync(ActorId, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Handle_rejects_blank_name_without_adding_the_project(string? name)
    {
        var result = await CreateSut().Handle(new CreateProjectCommand(name, null), CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorType.Validation, result.Error!.Type);
        Assert.Equal("project.name.empty", result.Error.Code);
        _repository.Verify(repository => repository.Add(It.IsAny<Project>()), Times.Never);
        _members.Verify(members => members.Add(It.IsAny<ProjectMember>()), Times.Never);
        _accessVersions.Verify(
            accessVersions => accessVersions.IncrementAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Handle_rejects_name_longer_than_the_domain_limit()
    {
        var result = await CreateSut().Handle(
            new CreateProjectCommand(new string('a', 151), null),
            CancellationToken.None);

        Assert.Equal("project.name.too_long", result.Error!.Code);
        _repository.Verify(repository => repository.Add(It.IsAny<Project>()), Times.Never);
    }

    [Fact]
    public async Task Handle_rejects_description_longer_than_the_domain_limit()
    {
        var result = await CreateSut().Handle(
            new CreateProjectCommand("A", new string('d', 2001)),
            CancellationToken.None);

        Assert.Equal("project.description.too_long", result.Error!.Code);
        _repository.Verify(repository => repository.Add(It.IsAny<Project>()), Times.Never);
        _members.Verify(members => members.Add(It.IsAny<ProjectMember>()), Times.Never);
    }

    [Fact]
    public async Task Handle_without_an_authenticated_actor_is_unauthorized_and_adds_nothing()
    {
        var anonymous = new Mock<ICurrentUser>(MockBehavior.Strict);
        anonymous.SetupGet(user => user.IsAuthenticated).Returns(false);
        anonymous.SetupGet(user => user.UserId).Returns((Guid?)null);
        var sut = new CreateProjectCommandHandler(
            _repository.Object,
            _members.Object,
            anonymous.Object,
            _unitOfWork.Object,
            _accessVersions.Object,
            _timeProvider.Object);

        var result = await sut.Handle(new CreateProjectCommand("A", null), CancellationToken.None);

        Assert.Equal(ErrorType.Unauthorized, result.Error!.Type);
        _repository.Verify(repository => repository.Add(It.IsAny<Project>()), Times.Never);
        _members.Verify(members => members.Add(It.IsAny<ProjectMember>()), Times.Never);
        _accessVersions.Verify(
            accessVersions => accessVersions.IncrementAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }
}
