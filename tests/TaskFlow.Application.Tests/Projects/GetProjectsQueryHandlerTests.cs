using Moq;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Contracts;
using TaskFlow.Application.Projects.Queries.GetProjects;

namespace TaskFlow.Application.Tests.Projects;

public class GetProjectsQueryHandlerTests
{
    private readonly Mock<IProjectReader> _reader = new(MockBehavior.Strict);

    private GetProjectsQueryHandler CreateSut() => new(_reader.Object);

    [Fact]
    public async Task Handle_uses_the_default_paging_when_it_is_omitted()
    {
        _reader
            .Setup(reader => reader.ListAsync(0, GetProjectsQuery.DefaultPageSize, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PagedResult<ProjectDto>([], 0, GetProjectsQuery.DefaultPageSize, 0));

        var result = await CreateSut().Handle(new GetProjectsQuery(null, null), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(0, result.Value.Offset);
        Assert.Equal(GetProjectsQuery.DefaultPageSize, result.Value.PageSize);
        _reader.Verify(
            reader => reader.ListAsync(0, GetProjectsQuery.DefaultPageSize, It.IsAny<CancellationToken>()),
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
            .Setup(reader => reader.ListAsync(offset, pageSize, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PagedResult<ProjectDto>([], offset, pageSize, 0));

        var result = await CreateSut().Handle(new GetProjectsQuery(offset, pageSize), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(offset, result.Value.Offset);
        Assert.Equal(pageSize, result.Value.PageSize);
        _reader.Verify(reader => reader.ListAsync(offset, pageSize, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_returns_an_empty_page_when_nothing_matches()
    {
        _reader
            .Setup(reader => reader.ListAsync(5, 10, It.IsAny<CancellationToken>()))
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
            .Setup(reader => reader.ListAsync(0, 20, It.IsAny<CancellationToken>()))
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
            .Setup(reader => reader.ListAsync(0, 20, cts.Token))
            .ReturnsAsync(new PagedResult<ProjectDto>([], 0, 20, 0));

        var result = await CreateSut().Handle(new GetProjectsQuery(null, null), cts.Token);

        Assert.True(result.IsSuccess);
        _reader.Verify(reader => reader.ListAsync(0, 20, cts.Token), Times.Once);
    }
}
