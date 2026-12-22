using TaskFlow.Application.Contracts;

namespace TaskFlow.API.Contracts;

public sealed record MeResponse(
    Guid UserId,
    string? UserName,
    bool IsAuthenticated,
    IReadOnlyList<string> Roles,
    IReadOnlyList<MeClaimResponse> Claims)
{
    internal static MeResponse From(CurrentUserDto currentUser) => new(
        currentUser.UserId,
        currentUser.UserName,
        currentUser.IsAuthenticated,
        currentUser.Roles,
        currentUser.Claims.Select(claim => new MeClaimResponse(claim.Type, claim.Value)).ToArray());
}

public sealed record MeClaimResponse(string Type, string Value);

public sealed record MePermissionsResponse(IReadOnlyList<string> Permissions);
