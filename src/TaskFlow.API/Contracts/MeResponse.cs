namespace TaskFlow.API.Contracts;

public sealed record MeResponse(
    Guid UserId,
    string? UserName,
    bool IsAuthenticated,
    IReadOnlyList<string> Roles,
    IReadOnlyList<MeClaimResponse> Claims);

public sealed record MeClaimResponse(string Type, string Value);

public sealed record MePermissionsResponse(IReadOnlyList<string> Permissions);
