using TaskFlow.Application.Contracts;

namespace TaskFlow.Application.Abstractions;

/// <summary>Read-side access to project members; returns DTOs only.</summary>
public interface IProjectMemberReader
{
    Task<PagedResult<ProjectMemberDto>> ListAsync(
        Guid projectId,
        Guid actorId,
        int offset,
        int pageSize,
        bool? isActive,
        CancellationToken cancellationToken);
}
