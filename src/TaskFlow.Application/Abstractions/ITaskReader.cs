using TaskFlow.Application.Contracts;
using TaskFlow.Domain.Tasks;

namespace TaskFlow.Application.Abstractions;

/// <summary>
/// Read-side access to tasks. List queries apply the access scope in SQL before counting and paging;
/// projections are never tracked and never load the full table into memory.
/// </summary>
public interface ITaskReader
{
    /// <summary>Loads one task scoped by both project id and task id, without applying the actor scope.</summary>
    Task<TaskDto?> GetByIdAsync(Guid projectId, Guid taskId, CancellationToken cancellationToken);

    Task<PagedResult<TaskDto>> ListAsync(
        Guid projectId,
        Guid actorId,
        int offset,
        int pageSize,
        string? search,
        TaskItemStatus? status,
        CancellationToken cancellationToken);

    Task<PagedResult<TaskDto>> ListMyTasksAsync(
        Guid actorId,
        int offset,
        int pageSize,
        string? search,
        TaskItemStatus? status,
        CancellationToken cancellationToken);
}
