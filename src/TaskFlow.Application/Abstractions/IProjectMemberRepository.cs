using TaskFlow.Domain.Projects;

namespace TaskFlow.Application.Abstractions;

/// <summary>Write-side access to project memberships. Persisting happens through <see cref="IUnitOfWork"/>.</summary>
public interface IProjectMemberRepository
{
    void Add(ProjectMember member);

    /// <summary>Loads a tracked membership, or null when the user has never been a member of the project.</summary>
    Task<ProjectMember?> FindAsync(Guid projectId, Guid userId, CancellationToken cancellationToken);

    void SetExpectedRowVersion(ProjectMember member, byte[] rowVersion);

    Task<int> CountActiveManagersAsync(Guid projectId, CancellationToken cancellationToken);

    Task<bool> HasOpenTasksAsync(Guid projectId, Guid userId, CancellationToken cancellationToken);
}
