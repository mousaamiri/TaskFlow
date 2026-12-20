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
            var page = (offset / pageSize) + 1;
            return Task.FromResult(new PagedResult<ProjectDto>([], page, pageSize, 0));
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
    [InlineData(1, 1, 0)]
    [InlineData(3, 100, 200)]
    public async Task List_accepts_boundary_values(int page, int size, int expectedOffset)
    {
        var result = await new ProjectQueries(_reader).ListAsync(page, size, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal((expectedOffset, size), _reader.LastList);
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(-1, 10)]
    [InlineData(1, 0)]
    [InlineData(1, 101)]
    public async Task List_rejects_out_of_contract_paging_without_reading(int page, int size)
    {
        var result = await new ProjectQueries(_reader).ListAsync(page, size, CancellationToken.None);

        Assert.Equal(ErrorType.Validation, result.Error!.Type);
        Assert.Null(_reader.LastList);
    }

    [Theory]
    [InlineData(int.MaxValue, 20)]
    [InlineData(int.MaxValue, 100)]
    [InlineData(21_474_838, 100)]
    [InlineData(107_374_184, 20)]
    public async Task List_rejects_page_whose_offset_overflows_int32_without_reading(int page, int size)
    {
        var result = await new ProjectQueries(_reader).ListAsync(page, size, CancellationToken.None);

        Assert.Equal(ErrorType.Validation, result.Error!.Type);
        Assert.Equal("paging.page.out_of_range", result.Error.Code);
        Assert.Null(_reader.LastList);
    }

    [Theory]
    [InlineData(21_474_837, 100, 2_147_483_600)]
    [InlineData(1_073_741_823, 2, 2_147_483_644)]
    public async Task List_accepts_page_whose_offset_fits_int32(int page, int size, int expectedOffset)
    {
        var result = await new ProjectQueries(_reader).ListAsync(page, size, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal((expectedOffset, size), _reader.LastList);
    }
}
