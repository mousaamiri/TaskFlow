using Moq;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Common;
using TaskFlow.Application.Contracts;
using TaskFlow.Application.Projects.Queries.GetProjects;

namespace TaskFlow.Application.Tests.Projects;

public class GetProjectsQueryHandlerTests
{
    private static readonly Guid ActorId = Guid.NewGuid();

    private readonly Mock<IProjectReader> _reader = new(MockBehavior.Strict);
    private readonly Mock<ICurrentUser> _currentUser = new(MockBehavior.Strict);

    public GetProjectsQueryHandlerTests()
    {
        _currentUser.SetupGet(user => user.IsAuthenticated).Returns(true);
        _currentUser.SetupGet(user => user.UserId).Returns(ActorId);
    }

    private GetProjectsQueryHandler CreateSut() => new(_reader.Object, _currentUser.Object);

    [Fact]
    public async Task Handle_uses_the_default_paging_when_it_is_omitted()
    {
        _reader
            .Setup(reader => reader.ListAsync(
                ActorId,
                0,
                GetProjectsQuery.DefaultPageSize,
                null,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PagedResult<ProjectDto>([], 0, GetProjectsQuery.DefaultPageSize, 0));

        var result = await CreateSut().Handle(new GetProjectsQuery(null, null), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(0, result.Value.Offset);
        Assert.Equal(GetProjectsQuery.DefaultPageSize, result.Value.PageSize);
        _reader.Verify(
            reader => reader.ListAsync(
                ActorId,
                0,
                GetProjectsQuery.DefaultPageSize,
                null,
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 100)]
    [InlineData(15, 10)]
    [InlineData(int.MaxValue, 100)]
    public async Task Handle_passes_the_exact_offset_and_page_size_to_the_reader(int offset, int pageSize)
    {
        _reader
            .Setup(reader => reader.ListAsync(ActorId, offset, pageSize, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PagedResult<ProjectDto>([], offset, pageSize, 0));

        var result = await CreateSut().Handle(new GetProjectsQuery(offset, pageSize), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(offset, result.Value.Offset);
        Assert.Equal(pageSize, result.Value.PageSize);
        _reader.Verify(
            reader => reader.ListAsync(ActorId, offset, pageSize, null, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_returns_an_empty_page_when_nothing_matches()
    {
        _reader
            .Setup(reader => reader.ListAsync(ActorId, 5, 10, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PagedResult<ProjectDto>([], 5, 10, 0));

        var result = await CreateSut().Handle(new GetProjectsQuery(5, 10), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Empty(result.Value.Items);
        Assert.Equal(0, result.Value.TotalCount);
    }

    [Fact]
    public async Task Handle_returns_every_item_the_reader_projects_in_the_same_order()
    {
        var items = Enumerable.Range(0, 3)
            .Select(index => new ProjectDto(
                Guid.NewGuid(),
                $"P{index}",
                null,
                DateTimeOffset.UnixEpoch.AddMinutes(-index),
                [1]))
            .ToArray();
        _reader
            .Setup(reader => reader.ListAsync(ActorId, 0, 20, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PagedResult<ProjectDto>(items, 0, 20, 42));

        var result = await CreateSut().Handle(new GetProjectsQuery(0, 20), CancellationToken.None);

        Assert.Equal(items, result.Value.Items);
        Assert.Equal(42, result.Value.TotalCount);
    }

    [Fact]
    public async Task Handle_forwards_the_cancellation_token_to_the_reader()
    {
        using var cts = new CancellationTokenSource();
        _reader
            .Setup(reader => reader.ListAsync(ActorId, 0, 20, null, cts.Token))
            .ReturnsAsync(new PagedResult<ProjectDto>([], 0, 20, 0));

        var result = await CreateSut().Handle(new GetProjectsQuery(null, null), cts.Token);

        Assert.True(result.IsSuccess);
        _reader.Verify(reader => reader.ListAsync(ActorId, 0, 20, null, cts.Token), Times.Once);
    }

    [Fact]
    public async Task Handle_forwards_the_search_term_to_the_reader()
    {
        _reader
            .Setup(reader => reader.ListAsync(ActorId, 0, 20, "apollo", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PagedResult<ProjectDto>([], 0, 20, 0));

        var result = await CreateSut().Handle(new GetProjectsQuery(null, null, "apollo"), CancellationToken.None);

        Assert.True(result.IsSuccess);
        _reader.Verify(
            reader => reader.ListAsync(ActorId, 0, 20, "apollo", It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_without_an_authenticated_actor_is_unauthorized_and_reads_nothing()
    {
        var anonymous = new Mock<ICurrentUser>(MockBehavior.Strict);
        anonymous.SetupGet(user => user.IsAuthenticated).Returns(false);
        anonymous.SetupGet(user => user.UserId).Returns((Guid?)null);
        var sut = new GetProjectsQueryHandler(_reader.Object, anonymous.Object);

        var result = await sut.Handle(new GetProjectsQuery(null, null), CancellationToken.None);

        Assert.Equal(ErrorType.Unauthorized, result.Error!.Type);
        _reader.Verify(
            reader => reader.ListAsync(
                It.IsAny<Guid>(),
                It.IsAny<int>(),
                It.IsAny<int>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }
}
