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
        int? page,
        int? pageSize,
        CancellationToken cancellationToken)
    {
        var effectivePage = page ?? 1;
        var effectiveSize = pageSize ?? DefaultPageSize;

        if (effectivePage < 1)
        {
            return Error.Validation("paging.page.invalid", "Page must be 1 or greater.");
        }

        if (effectiveSize is < 1 or > MaxPageSize)
        {
            return Error.Validation(
                "paging.page_size.invalid",
                $"Page size must be between 1 and {MaxPageSize}.");
        }

        // Compute in long so a large page cannot overflow int32 before validation.
        var offset = (long)(effectivePage - 1) * effectiveSize;
        if (offset > int.MaxValue)
        {
            return Error.Validation(
                "paging.page.out_of_range",
                "The requested page is outside the supported range.");
        }

        return await _reader.ListAsync((int)offset, effectiveSize, cancellationToken);
    }
}
