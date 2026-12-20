using TaskFlow.Domain.Projects;

namespace TaskFlow.Application.Abstractions;

/// <summary>Write-side access to projects. Persisting happens through <see cref="IUnitOfWork"/>.</summary>
public interface IProjectRepository
{
    void Add(Project project);

    /// <summary>Loads a tracked project, or null when it does not exist.</summary>
    Task<Project?> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    void Remove(Project project);

    /// <summary>
    /// Tells the persistence layer which row version the caller based its change on,
    /// so a concurrent modification is detected when saving.
    /// </summary>
    void SetExpectedRowVersion(Project project, byte[] rowVersion);
}
