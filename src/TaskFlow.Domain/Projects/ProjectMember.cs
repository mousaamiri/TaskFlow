using TaskFlow.Domain.Common;

namespace TaskFlow.Domain.Projects;

/// <summary>
/// Membership of a user in one project with a local responsibility. The composite key
/// (<see cref="ProjectId"/>, <see cref="UserId"/>) is preserved across deactivation/reactivation so the
/// membership history is never replaced by a second row.
/// </summary>
public sealed class ProjectMember
{
    // Required by EF Core.
    private ProjectMember()
    {
    }

    private ProjectMember(
        Guid projectId,
        Guid userId,
        ProjectResponsibility responsibility,
        DateTimeOffset joinedAtUtc)
    {
        ProjectId = projectId;
        UserId = userId;
        Responsibility = responsibility;
        IsActive = true;
        JoinedAtUtc = joinedAtUtc;
    }

    public Guid ProjectId { get; private set; }

    public Guid UserId { get; private set; }

    public ProjectResponsibility Responsibility { get; private set; }

    public bool IsActive { get; private set; }

    public DateTimeOffset JoinedAtUtc { get; private set; }

    /// <summary>Optimistic concurrency token maintained by the database.</summary>
    public byte[] RowVersion { get; private set; } = [];

    public static ProjectMember Create(
        Guid projectId,
        Guid userId,
        ProjectResponsibility responsibility,
        DateTimeOffset nowUtc)
    {
        if (projectId == Guid.Empty)
        {
            throw new DomainException("member.project_id.empty", "Project id must not be empty.");
        }

        if (userId == Guid.Empty)
        {
            throw new DomainException("member.user_id.empty", "User id must not be empty.");
        }

        EnsureDefined(responsibility);

        return new ProjectMember(projectId, userId, responsibility, nowUtc.ToUniversalTime());
    }

    public void ChangeResponsibility(ProjectResponsibility responsibility)
    {
        EnsureDefined(responsibility);

        if (!IsActive)
        {
            throw new DomainException("member.inactive", "An inactive member cannot change responsibility.");
        }

        Responsibility = responsibility;
    }

    public void Deactivate()
    {
        if (!IsActive)
        {
            throw new DomainException("member.already_inactive", "The member is already inactive.");
        }

        IsActive = false;
    }

    public void Reactivate(ProjectResponsibility responsibility, DateTimeOffset nowUtc)
    {
        EnsureDefined(responsibility);

        if (IsActive)
        {
            throw new DomainException("member.already_active", "The member is already active.");
        }

        Responsibility = responsibility;
        IsActive = true;
        JoinedAtUtc = nowUtc.ToUniversalTime();
    }

    private static void EnsureDefined(ProjectResponsibility responsibility)
    {
        if (!Enum.IsDefined(responsibility))
        {
            throw new DomainException("member.responsibility.invalid", "Project responsibility is invalid.");
        }
    }
}
