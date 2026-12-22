namespace TaskFlow.Application.Contracts;

/// <summary>
/// The trusted subject of a token: the Identity user id plus the approved roles and claims that
/// claim aggregation produced for that user.
/// </summary>
public sealed record TokenSubject(Guid UserId, IReadOnlyList<string> Roles, IReadOnlyList<UserClaim> Claims);
