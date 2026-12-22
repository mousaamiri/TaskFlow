using TaskFlow.Domain.Projects;

namespace TaskFlow.Application.Abstractions;

/// <summary>Snapshot of one user's membership in one project, read without tracking.</summary>
public sealed record ProjectMembershipInfo(
    Guid ProjectId,
    Guid UserId,
    ProjectResponsibility Responsibility,
    bool IsActive);

/// <summary>Reads membership state for record-level decisions; returns null when no membership row exists.</summary>
public interface IProjectAccessReader
{
    Task<ProjectMembershipInfo?> FindMembershipAsync(
        Guid projectId,
        Guid userId,
        CancellationToken cancellationToken);
}
