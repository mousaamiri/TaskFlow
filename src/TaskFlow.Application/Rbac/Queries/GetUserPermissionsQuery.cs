using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Common;

namespace TaskFlow.Application.Rbac.Queries;

/// <summary>
/// Administrative inspection of one target user's effective global permissions. Requires <c>Rbac.Read</c>
/// and target-scope authorization; this is not a public permission oracle.
/// </summary>
[RequiresPermission(PermissionCodes.RbacRead)]
public sealed record GetUserPermissionsQuery(Guid UserId) : IQuery<UserPermissionsDto>;

public sealed class GetUserPermissionsQueryHandler(
    IRbacStore store,
    IPermissionService permissions,
    ICurrentUser currentUser) : IQueryHandler<GetUserPermissionsQuery, UserPermissionsDto>
{
    public async Task<Result<UserPermissionsDto>> Handle(
        GetUserPermissionsQuery request,
        CancellationToken cancellationToken)
    {
        if (!currentUser.IsAuthenticated || currentUser.UserId is not { } actorId)
        {
            return Error.Unauthorized("auth.unauthorized", "Authentication is required.");
        }

        var target = await store.FindUserAsync(request.UserId, cancellationToken);
        if (target is null)
        {
            return Error.NotFound("user.not_found", "User was not found.");
        }

        var actorRoles = await store.GetUserRolesAsync(actorId, cancellationToken);
        var targetRoles = await store.GetUserRolesAsync(request.UserId, cancellationToken);
        if (!RbacRules.CanManageTarget(actorRoles.Select(role => role.Name), targetRoles.Select(role => role.Name)))
        {
            return Error.NotFound("user.not_found", "User was not found.");
        }

        var effective = await permissions.GetPermissionsForTargetAsync(request.UserId, cancellationToken);
        return effective.IsSuccess
            ? new UserPermissionsDto(request.UserId, effective.Value)
            : Result.CreateFailure<Result<UserPermissionsDto>>(effective.Errors.ToArray());
    }
}
