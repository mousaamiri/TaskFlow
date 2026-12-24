using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Audit;
using TaskFlow.Application.Common;

namespace TaskFlow.Application.Rbac.Commands;

/// <summary>
/// Assigns one managed role to a target user. Requires <c>Roles.Assign</c>. Privileged role assignment or
/// privileged targets additionally require <c>Roles.AssignPrivileged</c> and a verified step-up assurance.
/// </summary>
[RequiresPermission(PermissionCodes.RolesAssign)]
public sealed record AssignRoleCommand(Guid UserId, Guid RoleId) : ICommand;

public sealed class AssignRoleCommandHandler(
    IRbacStore store,
    IPermissionService permissions,
    IPrivilegedAssurance assurance,
    ICurrentUser currentUser,
    IAuditLogWriter audit) : ICommandHandler<AssignRoleCommand>
{
    public async Task<Result> Handle(AssignRoleCommand request, CancellationToken cancellationToken)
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

        if (targetRoles.Any(item => item.Id == role.Id))
        {
            return Error.Conflict("role.already_assigned", "The user already has this role.");
        }

        return await store.AssignRoleAsync(request.UserId, role.Id, cancellationToken);
    }
}
