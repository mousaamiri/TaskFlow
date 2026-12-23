namespace TaskFlow.Application.Abstractions;

/// <summary>
/// Atomically increments the server-controlled access version of affected users so previously issued access
/// tokens become stale. Implementations must participate in the caller's active transaction and must never
/// lose a concurrent increment (set-based increment, not read-modify-write on a tracked entity).
/// </summary>
public interface IAccessVersionService
{
    /// <summary>Increments one user's access version. Throws if the user does not exist.</summary>
    Task IncrementAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Increments the access version of every user that holds the given role.</summary>
    Task IncrementRoleMembersAsync(Guid roleId, CancellationToken cancellationToken);

    /// <summary>Increments the access version of every user with an active membership in the given project.</summary>
    Task IncrementActiveProjectMembersAsync(Guid projectId, CancellationToken cancellationToken);
}
