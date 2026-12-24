using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Audit;
using TaskFlow.Application.Common;

namespace TaskFlow.Application.Rbac.Commands;

/// <summary>
/// Revokes one grant by id, scoped to its target user. Requires <c>Grants.Manage</c> and a verified step-up
/// assurance. History is preserved; a repeat revocation is a controlled conflict.
/// </summary>
[RequiresPermission(PermissionCodes.GrantsManage)]
public sealed record RevokeGrantCommand(Guid UserId, Guid GrantId) : ICommand;

public sealed class RevokeGrantCommandHandler(
    IRbacStore store,
    IPrivilegedAssurance assurance,
    ICurrentUser currentUser,
    IAuditLogWriter audit) : ICommandHandler<RevokeGrantCommand>
{
    public async Task<Result> Handle(RevokeGrantCommand request, CancellationToken cancellationToken)
    {
        if (!currentUser.IsAuthenticated || currentUser.UserId is not { } actorId)
        {
            return Error.Unauthorized("auth.unauthorized", "Authentication is required.");
        }

        if (!await assurance.HasVerifiedStepUpAsync(actorId, cancellationToken))
        {
            await audit.TryWriteIndependentAsync(
                new AuditEvent(actorId, AuditActions.SensitiveDenial, AuditResourceTypes.User, request.UserId.ToString(), AuditOutcomes.Denied),
                cancellationToken);
            return Error.Forbidden("privileged.step_up_required", "Step-up verification is required for this operation.");
        }

        if (actorId == request.UserId)
        {
            await audit.TryWriteIndependentAsync(
                new AuditEvent(actorId, AuditActions.SensitiveDenial, AuditResourceTypes.User, actorId.ToString(), AuditOutcomes.Denied),
                cancellationToken);
            return Error.Forbidden("rbac.self_operation", "You cannot revoke your own grant.");
        }

        var target = await store.FindUserAsync(request.UserId, cancellationToken);
        if (target is null)
        {
            return Error.NotFound("user.not_found", "User was not found.");
        }

        return await store.RevokeGrantAsync(request.UserId, request.GrantId, actorId, cancellationToken);
    }
}
