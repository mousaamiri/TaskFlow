namespace TaskFlow.Application.Contracts;

/// <summary>Approved role memberships and claims produced by claim aggregation for token issuance.</summary>
public sealed record UserClaims(IReadOnlyList<string> Roles, IReadOnlyList<UserClaim> Claims);
