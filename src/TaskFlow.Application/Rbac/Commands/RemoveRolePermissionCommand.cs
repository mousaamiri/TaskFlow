using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Audit;
using TaskFlow.Application.Common;

namespace TaskFlow.Application.Rbac.Commands;

/// <summary>
/// Removes one permission from an ordinary role's mapping. Requires <c>RolePermissions.Manage</c>; the role
/// must be ordinary and must not be held by the actor.
/// </summary>
[RequiresPermission(PermissionCodes.RolePermissionsManage)]
public sealed record RemoveRolePermissionCommand(Guid RoleId, string? PermissionCode) : ICommand;

public sealed class RemoveRolePermissionCommandHandler(
    IRbacStore store,
    ICurrentUser currentUser,
    IAuditLogWriter audit) : ICommandHandler<RemoveRolePermissionCommand>
{
    public async Task<Result> Handle(RemoveRolePermissionCommand request, CancellationToken cancellationToken)
    {
        if (!currentUser.IsAuthenticated || currentUser.UserId is not { } actorId)
        {
            return Error.Unauthorized("auth.unauthorized", "Authentication is required.");
        }

        var role = await store.FindRoleByIdAsync(request.RoleId, cancellationToken);
        if (role is null)
        {
            return Error.NotFound("role.not_found", "Role was not found.");
        }

        if (!RbacCatalog.TryGetPermission(request.PermissionCode, out var permission))
        {
            return Error.Validation("permission.unknown", "Unknown permission code.");
        }

        var actorRoles = await store.GetUserRolesAsync(actorId, cancellationToken);
        if (!RbacRules.CanEditRoleMapping(actorRoles.Select(item => item.Name), role.Name))
        {
            await audit.TryWriteIndependentAsync(
                new AuditEvent(actorId, AuditActions.SensitiveDenial, AuditResourceTypes.Role, request.RoleId.ToString(), AuditOutcomes.Denied),
                cancellationToken);
            return Error.Forbidden("rbac.role_protected", "This role mapping cannot be modified.");
        }

        return await store.RemoveRolePermissionAsync(role.Id, permission.Id, cancellationToken);
    }
}
