using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Common;

namespace TaskFlow.Application.Rbac.Queries;

/// <summary>
/// Returns the authenticated caller's current global capabilities (sorted, distinct). This is explicitly
/// global capability only and never record access; it is available to any authenticated user, including
/// users with zero roles.
/// </summary>
public sealed record GetCurrentUserPermissionsQuery : IQuery<IReadOnlyList<string>>;

public sealed class GetCurrentUserPermissionsQueryHandler(
    IPermissionService permissions,
    ICurrentUser currentUser) : IQueryHandler<GetCurrentUserPermissionsQuery, IReadOnlyList<string>>
{
    public async Task<Result<IReadOnlyList<string>>> Handle(
        GetCurrentUserPermissionsQuery request,
        CancellationToken cancellationToken)
    {
        if (!currentUser.IsAuthenticated || currentUser.UserId is null)
        {
            return Error.Unauthorized("auth.unauthorized", "Authentication is required.");
        }

        var effective = await permissions.GetCurrentActorPermissionsAsync(cancellationToken);
        return Result<IReadOnlyList<string>>.Success(effective);
    }
}
