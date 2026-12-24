using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Audit;
using TaskFlow.Application.Common;
using TaskFlow.Application.Rbac;

namespace TaskFlow.Application.Accounts;

/// <summary>
/// Deactivates a target account. Requires <c>Users.Manage</c>. A privileged target additionally requires a
/// verified step-up assurance; the last eligible SuperAdmin is protected inside the write transaction.
/// </summary>
[RequiresPermission(PermissionCodes.UsersManage)]
public sealed record DeactivateAccountCommand(Guid UserId) : ICommand;

public sealed class DeactivateAccountCommandHandler(
    IRbacStore store,
    IPermissionService permissions,
    IPrivilegedAssurance assurance,
    ICurrentUser currentUser,
    IAccountStatusService status,
    IAuditLogWriter audit) : ICommandHandler<DeactivateAccountCommand>
{
    public async Task<Result> Handle(DeactivateAccountCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(permissions);

        if (!currentUser.IsAuthenticated || currentUser.UserId is not { } actorId)
        {
            return Error.Unauthorized("auth.unauthorized", "Authentication is required.");
        }

        if (actorId == request.UserId)
        {
            await audit.TryWriteIndependentAsync(
                new AuditEvent(actorId, AuditActions.SensitiveDenial, AuditResourceTypes.User, actorId.ToString(), AuditOutcomes.Denied),
                cancellationToken);
            return Error.Forbidden("account.self_deactivation", "You cannot change your own account status.");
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

        if (targetRoles.Any(role => role.IsPrivileged)
            && !await assurance.HasVerifiedStepUpAsync(actorId, cancellationToken))
        {
            await audit.TryWriteIndependentAsync(
                new AuditEvent(actorId, AuditActions.SensitiveDenial, AuditResourceTypes.User, request.UserId.ToString(), AuditOutcomes.Denied),
                cancellationToken);
            return Error.Forbidden(
                "privileged.step_up_required",
                "Step-up verification is required for this operation.");
        }

        return await status.SetActiveAsync(request.UserId, false, cancellationToken, actorId);
    }
}
