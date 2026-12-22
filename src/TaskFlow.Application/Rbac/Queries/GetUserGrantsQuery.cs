using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Common;

namespace TaskFlow.Application.Rbac.Queries;

/// <summary>
/// Lists the grant history for one target user. Requires <c>Grants.Manage</c> and a verified step-up
/// assurance; the production assurance always denies until Phase 10 provides 2FA/step-up.
/// </summary>
[RequiresPermission(PermissionCodes.GrantsManage)]
public sealed record GetUserGrantsQuery(Guid UserId) : IQuery<UserGrantsDto>;

public sealed class GetUserGrantsQueryHandler(
    IRbacStore store,
    IPrivilegedAssurance assurance,
    ICurrentUser currentUser) : IQueryHandler<GetUserGrantsQuery, UserGrantsDto>
{
    public async Task<Result<UserGrantsDto>> Handle(GetUserGrantsQuery request, CancellationToken cancellationToken)
    {
        if (!currentUser.IsAuthenticated || currentUser.UserId is not { } actorId)
        {
            return Error.Unauthorized("auth.unauthorized", "Authentication is required.");
        }

        if (!await assurance.HasVerifiedStepUpAsync(actorId, cancellationToken))
        {
            return Error.Forbidden("privileged.step_up_required", "Step-up verification is required for this operation.");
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

        var grants = await store.ListGrantsAsync(request.UserId, cancellationToken);
        IReadOnlyList<GrantDto> dtos = grants
            .OrderByDescending(grant => grant.GrantedAtUtc)
            .ThenBy(grant => grant.Id)
            .Select(ToDto)
            .ToArray();
        return new UserGrantsDto(request.UserId, dtos);
    }

    private static GrantDto ToDto(GrantInfo grant) => new(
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
