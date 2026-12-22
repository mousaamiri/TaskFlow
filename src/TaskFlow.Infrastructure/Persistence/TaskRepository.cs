using Microsoft.EntityFrameworkCore;
using TaskFlow.Application.Abstractions;
using TaskFlow.Domain.Tasks;

namespace TaskFlow.Infrastructure.Persistence;

internal sealed class TaskRepository(TaskFlowDbContext context) : ITaskRepository
{
    public void Add(TaskItem task) => context.TaskItems.Add(task);

    public Task<TaskItem?> FindAsync(Guid projectId, Guid taskId, CancellationToken cancellationToken) =>
        context.TaskItems.FirstOrDefaultAsync(
            task => task.ProjectId == projectId && task.Id == taskId,
            cancellationToken);

    public void SetExpectedRowVersion(TaskItem task, byte[] rowVersion) =>
        context.Entry(task).Property(candidate => candidate.RowVersion).OriginalValue = rowVersion;

    public Task<bool> AnyForProjectAsync(Guid projectId, CancellationToken cancellationToken) =>
        context.TaskItems.AnyAsync(task => task.ProjectId == projectId, cancellationToken);
}
