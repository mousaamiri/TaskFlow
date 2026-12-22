using Moq;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Authorization;
using TaskFlow.Application.Common;
using TaskFlow.Application.Contracts;
using TaskFlow.Application.Projects.Queries.GetProjectById;
using TaskFlow.Domain.Projects;

namespace TaskFlow.Application.Tests.Projects;

public class GetProjectByIdQueryHandlerTests
{
    private static readonly Guid ActorId = Guid.NewGuid();

    private readonly Mock<IProjectReader> _reader = new(MockBehavior.Strict);
    private readonly Mock<IProjectAccessReader> _accessReader = new(MockBehavior.Strict);
    private readonly Mock<IResourceAccess> _resourceAccess = new(MockBehavior.Strict);
    private readonly Mock<ICurrentUser> _currentUser = new(MockBehavior.Strict);

    public GetProjectByIdQueryHandlerTests()
    {
        _currentUser.SetupGet(user => user.IsAuthenticated).Returns(true);
        _currentUser.SetupGet(user => user.UserId).Returns(ActorId);
    }

    private GetProjectByIdQueryHandler CreateSut() =>
        new(_reader.Object, _accessReader.Object, _resourceAccess.Object, _currentUser.Object);

    private void AllowActiveMember(Guid projectId)
    {
        _accessReader
            .Setup(reader => reader.FindMembershipAsync(projectId, ActorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProjectMembershipInfo(
                projectId,
                ActorId,
                ProjectResponsibility.Employee,
                true));
        _resourceAccess
            .Setup(access => access.AuthorizeAsync(It.IsAny<ResourceAccessRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ResourceAccessDecision.Allowed());
    }

    [Fact]
    public async Task Handle_returns_the_dto_when_the_project_exists()
    {
        var dto = new ProjectDto(Guid.NewGuid(), "A", null, DateTimeOffset.UnixEpoch, [1]);
        AllowActiveMember(dto.Id);
        _reader
            .Setup(reader => reader.GetByIdAsync(dto.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(dto);

        var result = await CreateSut().Handle(new GetProjectByIdQuery(dto.Id), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(dto, result.Value);
        _reader.Verify(reader => reader.GetByIdAsync(dto.Id, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_returns_not_found_when_the_project_is_missing()
    {
        var id = Guid.NewGuid();
        AllowActiveMember(id);
        _reader
            .Setup(reader => reader.GetByIdAsync(id, It.IsAny<CancellationToken>()))
            .ReturnsAsync((ProjectDto?)null);

        var result = await CreateSut().Handle(new GetProjectByIdQuery(id), CancellationToken.None);

        Assert.Equal(ErrorType.NotFound, result.Error!.Type);
        Assert.Equal("project.not_found", result.Error.Code);
        _reader.Verify(reader => reader.GetByIdAsync(id, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_asks_the_reader_for_the_requested_id()
    {
        var requested = Guid.NewGuid();
        var other = Guid.NewGuid();
        AllowActiveMember(requested);
        _reader
            .Setup(reader => reader.GetByIdAsync(requested, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProjectDto(other, "A", null, DateTimeOffset.UnixEpoch, [1]));

        var result = await CreateSut().Handle(new GetProjectByIdQuery(requested), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(other, result.Value.Id);
        _reader.Verify(reader => reader.GetByIdAsync(requested, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_forwards_the_cancellation_token_to_the_reader()
    {
        using var cts = new CancellationTokenSource();
        var id = Guid.NewGuid();
        AllowActiveMember(id);
        _reader
            .Setup(reader => reader.GetByIdAsync(id, cts.Token))
            .ReturnsAsync(new ProjectDto(id, "A", null, DateTimeOffset.UnixEpoch, [1]));

        var result = await CreateSut().Handle(new GetProjectByIdQuery(id), cts.Token);

        Assert.True(result.IsSuccess);
        _reader.Verify(reader => reader.GetByIdAsync(id, cts.Token), Times.Once);
    }

    [Fact]
    public async Task Handle_hides_a_project_from_a_non_member_without_reading_it()
    {
        var id = Guid.NewGuid();
        _accessReader
            .Setup(reader => reader.FindMembershipAsync(id, ActorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((ProjectMembershipInfo?)null);
        _resourceAccess
            .Setup(access => access.AuthorizeAsync(It.IsAny<ResourceAccessRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ResourceAccessDecision.Denied(Error.NotFound("project.not_found", "not found")));

        var result = await CreateSut().Handle(new GetProjectByIdQuery(id), CancellationToken.None);

        Assert.Equal(ErrorType.NotFound, result.Error!.Type);
        Assert.Equal("project.not_found", result.Error.Code);
        _reader.Verify(reader => reader.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_without_an_authenticated_actor_is_unauthorized_and_reads_nothing()
    {
        var anonymous = new Mock<ICurrentUser>(MockBehavior.Strict);
        anonymous.SetupGet(user => user.IsAuthenticated).Returns(false);
        anonymous.SetupGet(user => user.UserId).Returns((Guid?)null);
        var sut = new GetProjectByIdQueryHandler(
            _reader.Object,
            _accessReader.Object,
            _resourceAccess.Object,
            anonymous.Object);

        var result = await sut.Handle(new GetProjectByIdQuery(Guid.NewGuid()), CancellationToken.None);

        Assert.Equal(ErrorType.Unauthorized, result.Error!.Type);
        _reader.Verify(reader => reader.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
