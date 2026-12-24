using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Audit;
using TaskFlow.Application.Common;

namespace TaskFlow.Application.Rbac.Commands;

/// <summary>
/// Creates a positive, time-limited exceptional grant of one business permission to one target user.
/// Requires <c>Grants.Manage</c> and a verified step-up assurance.
/// </summary>
[RequiresPermission(PermissionCodes.GrantsManage)]
public sealed record CreateGrantCommand(
    Guid UserId,
    string? PermissionCode,
    string? Reason,
    DateTimeOffset? ExpiresAtUtc) : ICommand<GrantDto>;

public sealed class CreateGrantCommandHandler(
    IRbacStore store,
    IPrivilegedAssurance assurance,
    ICurrentUser currentUser,
    TimeProvider timeProvider,
    RbacOptions options,
    IAuditLogWriter audit) : ICommandHandler<CreateGrantCommand, GrantDto>
{
    public async Task<Result<GrantDto>> Handle(CreateGrantCommand request, CancellationToken cancellationToken)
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
            return Error.Forbidden("rbac.self_operation", "You cannot grant permissions to yourself.");
        }

        if (!RbacCatalog.TryGetPermission(request.PermissionCode, out var permission))
        {
            return Error.Validation("permission.unknown", "Unknown permission code.");
        }

        if (permission.IsAdministrative || !RbacRules.IsDelegableGrantCode(permission.Code))
        {
            return Error.Validation(
                "grant.permission.not_delegable",
                "Administrative capabilities cannot be granted as exceptional grants.");
        }

        if (request.ExpiresAtUtc is not { } expiresAtUtc)
        {
            return Error.Validation("grant.expiry.required", "An expiry timestamp is required.");
        }

        if (expiresAtUtc.Offset != TimeSpan.Zero)
        {
            return Error.Validation("grant.expiry.not_utc", "The expiry must be a UTC timestamp.");
        }

        var now = timeProvider.GetUtcNow();
        if (expiresAtUtc <= now)
        {
            return Error.Validation("grant.expiry.not_future", "The expiry must be strictly in the future.");
        }

        if (expiresAtUtc > now.Add(options.MaxGrantLifetime))
        {
            return Error.Validation(
                "grant.expiry.too_far",
                $"The expiry must not exceed {options.MaxGrantLifetimeDays} days from now.");
        }

        var target = await store.FindUserAsync(request.UserId, cancellationToken);
        if (target is null)
        {
            return Error.NotFound("user.not_found", "User was not found.");
        }

        var actorRoles = await store.GetUserRolesAsync(actorId, cancellationToken);
        var targetRoles = await store.GetUserRolesAsync(request.UserId, cancellationToken);
        if (!RbacRules.CanManageTarget(actorRoles.Select(item => item.Name), targetRoles.Select(item => item.Name)))
        {
            return Error.NotFound("user.not_found", "User was not found.");
        }

        var created = await store.CreateGrantAsync(
            request.UserId,
            permission.Id,
            request.Reason ?? string.Empty,
            expiresAtUtc,
            actorId,
            cancellationToken);

        if (!created.IsSuccess)
        {
            return Result.CreateFailure<Result<GrantDto>>(created.Errors.ToArray());
        }

        var grant = created.Value;
        return new GrantDto(
            grant.Id,
            grant.UserId,
            grant.PermissionCode,
            grant.GrantedBy,
            grant.Reason,
            grant.GrantedAtUtc,
            grant.ExpiresAtUtc,
            grant.RevokedAtUtc,
            grant.RevokedBy);
    }
}
