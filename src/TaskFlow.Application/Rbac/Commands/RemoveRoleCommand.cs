using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Audit;
using TaskFlow.Application.Common;

namespace TaskFlow.Application.Rbac.Commands;

/// <summary>
/// Removes one managed role from a target user. Requires <c>Roles.Assign</c>. Privileged role removal or
/// privileged targets additionally require <c>Roles.AssignPrivileged</c> and a verified step-up assurance;
/// the last eligible SuperAdmin is protected inside the write transaction.
/// </summary>
[RequiresPermission(PermissionCodes.RolesAssign)]
public sealed record RemoveRoleCommand(Guid UserId, Guid RoleId) : ICommand;

public sealed class RemoveRoleCommandHandler(
    IRbacStore store,
    IPermissionService permissions,
    IPrivilegedAssurance assurance,
    ICurrentUser currentUser,
    IAuditLogWriter audit) : ICommandHandler<RemoveRoleCommand>
{
    public async Task<Result> Handle(RemoveRoleCommand request, CancellationToken cancellationToken)
    {
        if (!currentUser.IsAuthenticated || currentUser.UserId is not { } actorId)
        {
            return Error.Unauthorized("auth.unauthorized", "Authentication is required.");
        }

        if (actorId == request.UserId)
        {
            await audit.TryWriteIndependentAsync(
                new AuditEvent(actorId, AuditActions.SensitiveDenial, AuditResourceTypes.User, actorId.ToString(), AuditOutcomes.Denied),
                cancellationToken);
            return Error.Forbidden("rbac.self_operation", "You cannot change your own roles.");
        }

        var target = await store.FindUserAsync(request.UserId, cancellationToken);
        if (target is null)
        {
            return Error.NotFound("user.not_found", "User was not found.");
        }

        var role = await store.FindRoleByIdAsync(request.RoleId, cancellationToken);
        if (role is null)
        {
            return Error.NotFound("role.not_found", "Role was not found.");
        }

        var actorRoles = await store.GetUserRolesAsync(actorId, cancellationToken);
        var targetRoles = await store.GetUserRolesAsync(request.UserId, cancellationToken);
        if (!RbacRules.CanManageTarget(actorRoles.Select(item => item.Name), targetRoles.Select(item => item.Name)))
        {
            return Error.NotFound("user.not_found", "User was not found.");
        }

        if (role.IsPrivileged)
        {
            var decision = await permissions.EvaluateCurrentActorAsync(
                PermissionCodes.RolesAssignPrivileged,
                cancellationToken);
            if (!decision.IsAllowed)
            {
                await audit.TryWriteIndependentAsync(
                    new AuditEvent(actorId, AuditActions.SensitiveDenial, AuditResourceTypes.User, request.UserId.ToString(), AuditOutcomes.Denied),
                    cancellationToken);
                return decision.Error!;
            }

            if (!await assurance.HasVerifiedStepUpAsync(actorId, cancellationToken))
            {
                await audit.TryWriteIndependentAsync(
                    new AuditEvent(actorId, AuditActions.SensitiveDenial, AuditResourceTypes.User, request.UserId.ToString(), AuditOutcomes.Denied),
                    cancellationToken);
                return Error.Forbidden(
                    "privileged.step_up_required",
                    "Step-up verification is required for this operation.");
            }
        }

        if (!targetRoles.Any(item => item.Id == role.Id))
        {
            return Error.NotFound("role.not_assigned", "The user does not have this role.");
        }

        return await store.RemoveRoleAsync(request.UserId, role.Id, cancellationToken);
    }
}
