using TaskFlow.Application.Abstractions;
using TaskFlow.Domain.Projects;

namespace TaskFlow.Application.Tests.Projects;

internal sealed class FakeProjectRepository : IProjectRepository
{
    public List<Project> Items { get; } = [];

    public List<(Project Project, byte[] RowVersion)> ExpectedVersions { get; } = [];

    public void Add(Project project) => Items.Add(project);

    public Task<Project?> GetByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Items.FirstOrDefault(p => p.Id == id));
    }

    public void Remove(Project project) => Items.Remove(project);

    public void SetExpectedRowVersion(Project project, byte[] rowVersion) =>
        ExpectedVersions.Add((project, rowVersion));
}

internal sealed class FakeUnitOfWork : IUnitOfWork
{
    public int SaveCount { get; private set; }

    public Exception? ThrowOnSave { get; set; }

    public Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (ThrowOnSave is not null)
        {
            throw ThrowOnSave;
        }

        SaveCount++;
        return Task.CompletedTask;
    }
}

internal sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}
