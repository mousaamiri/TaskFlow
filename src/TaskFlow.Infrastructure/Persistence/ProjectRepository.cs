using Microsoft.EntityFrameworkCore;
using TaskFlow.Application.Abstractions;
using TaskFlow.Domain.Projects;

namespace TaskFlow.Infrastructure.Persistence;

internal sealed class ProjectRepository(TaskFlowDbContext context) : IProjectRepository
{
    public void Add(Project project) => context.Projects.Add(project);

    public Task<Project?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        context.Projects.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);

    public void Remove(Project project) => context.Projects.Remove(project);

    public void SetExpectedRowVersion(Project project, byte[] rowVersion) =>
        context.Entry(project).Property(p => p.RowVersion).OriginalValue = rowVersion;
}
