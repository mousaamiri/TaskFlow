using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Common;
using TaskFlow.Application.Contracts;
using TaskFlow.Application.Projects;

namespace TaskFlow.Application.Tests.Projects;

public class ProjectQueriesTests
{
    private sealed class FakeReader : IProjectReader
    {
        public ProjectDto? Existing { get; set; }

        public (int Offset, int PageSize)? LastList { get; private set; }

        public Task<ProjectDto?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
            Task.FromResult(Existing is not null && Existing.Id == id ? Existing : null);

        public Task<PagedResult<ProjectDto>> ListAsync(int offset, int pageSize, CancellationToken cancellationToken)
        {
            LastList = (offset, pageSize);
            return Task.FromResult(new PagedResult<ProjectDto>([], offset, pageSize, 0));
        }
    }

    private readonly FakeReader _reader = new();

    [Fact]
    public async Task GetById_returns_dto_when_found()
    {
        var dto = new ProjectDto(Guid.NewGuid(), "A", null, DateTimeOffset.UnixEpoch, [1]);
        _reader.Existing = dto;

        var result = await new ProjectQueries(_reader).GetByIdAsync(dto.Id, CancellationToken.None);

        Assert.Equal(dto, result.Value);
    }

    [Fact]
    public async Task GetById_returns_not_found_when_missing()
    {
        var result = await new ProjectQueries(_reader).GetByIdAsync(Guid.NewGuid(), CancellationToken.None);

        Assert.Equal(ErrorType.NotFound, result.Error!.Type);
    }

    [Fact]
    public async Task List_uses_defaults_when_paging_is_omitted()
    {
        var result = await new ProjectQueries(_reader).ListAsync(null, null, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal((0, 20), _reader.LastList);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 100)]
    [InlineData(15, 10)]
    [InlineData(int.MaxValue, 100)]
    public async Task List_passes_exact_offset_to_reader(int offset, int size)
    {
        var result = await new ProjectQueries(_reader).ListAsync(offset, size, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal((offset, size), _reader.LastList);
        Assert.Equal(offset, result.Value.Offset);
    }

    [Theory]
    [InlineData(int.MinValue, 10)]
    [InlineData(-1, 10)]
    [InlineData(1, 0)]
    [InlineData(1, 101)]
    public async Task List_rejects_out_of_contract_paging_without_reading(int offset, int size)
    {
        var result = await new ProjectQueries(_reader).ListAsync(offset, size, CancellationToken.None);

        Assert.Equal(ErrorType.Validation, result.Error!.Type);
        Assert.Equal(offset < 0 ? "paging.offset.invalid" : "paging.page_size.invalid", result.Error.Code);
        Assert.Null(_reader.LastList);
    }
}
