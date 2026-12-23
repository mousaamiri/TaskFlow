namespace TaskFlow.Application.Contracts;

/// <summary>
/// The trusted subject of a token: the Identity user id, the access version the token is bound to,
/// plus the approved roles and claims that claim aggregation produced for that user.
/// </summary>
public sealed record TokenSubject(
    Guid UserId,
    long AccessVersion,
    IReadOnlyList<string> Roles,
    IReadOnlyList<UserClaim> Claims,
    Guid SessionId = default);
