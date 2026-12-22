using TaskFlow.Domain.Tasks;

namespace TaskFlow.Application.Abstractions;

/// <summary>Write-side access to tasks. Persisting happens through <see cref="IUnitOfWork"/>.</summary>
public interface ITaskRepository
{
    void Add(TaskItem task);

    /// <summary>Loads a tracked task scoped by both project id and task id, or null when it does not exist.</summary>
    Task<TaskItem?> FindAsync(Guid projectId, Guid taskId, CancellationToken cancellationToken);

    void SetExpectedRowVersion(TaskItem task, byte[] rowVersion);

    Task<bool> AnyForProjectAsync(Guid projectId, CancellationToken cancellationToken);
}
