using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Common;

namespace TaskFlow.Application.Rbac.Queries;

/// <summary>Lists one target user's managed roles. Requires <c>Rbac.Read</c> and target-scope authorization.</summary>
[RequiresPermission(PermissionCodes.RbacRead)]
public sealed record GetUserRolesQuery(Guid UserId) : IQuery<UserRolesDto>;

public sealed class GetUserRolesQueryHandler(IRbacStore store, ICurrentUser currentUser)
    : IQueryHandler<GetUserRolesQuery, UserRolesDto>
{
    public async Task<Result<UserRolesDto>> Handle(GetUserRolesQuery request, CancellationToken cancellationToken)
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
            // Hide out-of-scope targets the same way as missing ones so account existence is not leaked.
            return Error.NotFound("user.not_found", "User was not found.");
        }

        IReadOnlyList<RoleDto> roles = targetRoles
            .OrderBy(role => role.Name, StringComparer.Ordinal)
            .Select(role => new RoleDto(role.Id, role.Name, role.IsPrivileged))
            .ToArray();
        return new UserRolesDto(request.UserId, roles);
    }
}
