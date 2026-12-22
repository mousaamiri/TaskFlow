using TaskFlow.Application.Contracts;

namespace TaskFlow.Application.Abstractions;

/// <summary>Read-side access to projects; returns DTOs only.</summary>
public interface IProjectReader
{
    Task<ProjectDto?> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Returns one page of projects the actor is an active member of, in a stable order:
    /// CreatedAtUtc descending, then Id. The membership filter runs in SQL before counting and paging.
    /// <paramref name="offset"/> is the validated number of rows to skip; it must not exceed <see cref="int.MaxValue"/>.
    /// </summary>
    Task<PagedResult<ProjectDto>> ListAsync(
        Guid actorId,
        int offset,
        int pageSize,
        string? search,
        CancellationToken cancellationToken);
}
