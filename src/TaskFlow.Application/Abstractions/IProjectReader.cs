using TaskFlow.Application.Contracts;

namespace TaskFlow.Application.Abstractions;

/// <summary>Read-side access to projects; returns DTOs only.</summary>
public interface IProjectReader
{
    Task<ProjectDto?> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Returns one page of projects in a stable order: CreatedAtUtc descending, then Id.
    /// <paramref name="offset"/> is the validated number of rows to skip; it must not exceed <see cref="int.MaxValue"/>.
    /// </summary>
    Task<PagedResult<ProjectDto>> ListAsync(int offset, int pageSize, CancellationToken cancellationToken);
}
