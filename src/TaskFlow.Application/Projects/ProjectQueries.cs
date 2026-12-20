using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Common;
using TaskFlow.Application.Contracts;

namespace TaskFlow.Application.Projects;

/// <summary>Phase 01 read use cases for projects.</summary>
public sealed class ProjectQueries
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    private readonly IProjectReader _reader;

    public ProjectQueries(IProjectReader reader)
    {
        _reader = reader;
    }

    public async Task<Result<ProjectDto>> GetByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        var project = await _reader.GetByIdAsync(id, cancellationToken);

        return project is null
            ? Error.NotFound("project.not_found", "Project was not found.")
            : project;
    }

    public async Task<Result<PagedResult<ProjectDto>>> ListAsync(
        int? offset,
        int? pageSize,
        CancellationToken cancellationToken)
    {
        var effectiveOffset = offset ?? 0;
        var effectiveSize = pageSize ?? DefaultPageSize;

        if (effectiveOffset < 0)
        {
            return Error.Validation("paging.offset.invalid", "Offset must be zero or greater.");
        }

        if (effectiveSize is < 1 or > MaxPageSize)
        {
            return Error.Validation(
                "paging.page_size.invalid",
                $"Page size must be between 1 and {MaxPageSize}.");
        }

        return await _reader.ListAsync(effectiveOffset, effectiveSize, cancellationToken);
    }
}
