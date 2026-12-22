using TaskFlow.Application.Common;

namespace TaskFlow.Application.Rbac;

/// <summary>
/// Request-safe permission decisions. The current-actor operations always derive the actor from the
/// validated principal (<c>ICurrentUser</c>); there is no public arbitrary-user permission oracle.
/// </summary>
public interface IPermissionService
{
    /// <summary>Evaluates whether the authenticated current actor currently holds <paramref name="permissionCode"/>.</summary>
    Task<PermissionDecision> EvaluateCurrentActorAsync(string permissionCode, CancellationToken cancellationToken);

    /// <summary>Returns the current actor's effective global permission codes, sorted and distinct.</summary>
    Task<IReadOnlyList<string>> GetCurrentActorPermissionsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Administrative inspection of a specific target user's effective global permissions. The caller must
    /// hold <c>Rbac.Read</c>; target-scope rules are applied by the calling use case.
    /// </summary>
    Task<Result<IReadOnlyList<string>>> GetPermissionsForTargetAsync(Guid targetUserId, CancellationToken cancellationToken);
}
