using System.Collections.Frozen;

namespace TaskFlow.Application.Common.Security;

/// <summary>
/// Source-specific allowlists and conflict rules for claim aggregation. Persisted claims are accepted
/// only when their type is explicitly approved for their source, so sensitive or security-critical
/// values stored in Identity tables can never leak into or override a token.
/// </summary>
public static class ClaimPolicy
{
    /// <summary>Claim types accepted from AspNetUserClaims.</summary>
    public static FrozenSet<string> UserClaimAllowlist { get; } = new[]
    {
        CustomClaimTypes.Department,
        CustomClaimTypes.EmployeeCode,
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>Claim types accepted from AspNetRoleClaims.</summary>
    public static FrozenSet<string> RoleClaimAllowlist { get; } = new[]
    {
        CustomClaimTypes.OrganizationalScope,
        CustomClaimTypes.TeamCategory,
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>Claim types that legitimately carry more than one distinct value.</summary>
    public static FrozenSet<string> MultiValuedClaimTypes { get; } = new[]
    {
        CustomClaimTypes.Role,
        CustomClaimTypes.TeamCategory,
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>Claim types that may appear in an issued token after aggregation.</summary>
    public static FrozenSet<string> ApprovedClaimTypes { get; } = UserClaimAllowlist
        .Concat(RoleClaimAllowlist)
        .Append(CustomClaimTypes.Name)
        .Append(CustomClaimTypes.EmailVerified)
        .ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// Claim types exposed by the current-user adapter. <c>name</c> is surfaced as the typed user name
    /// instead of appearing in the claim list.
    /// </summary>
    public static FrozenSet<string> ExposedClaimTypes { get; } = UserClaimAllowlist
        .Concat(RoleClaimAllowlist)
        .Append(CustomClaimTypes.EmailVerified)
        .ToFrozenSet(StringComparer.Ordinal);

    /// <summary>Security-critical claim types that persisted user or role claims may never override.</summary>
    public static FrozenSet<string> ReservedClaimTypes { get; } = new[]
    {
        CustomClaimTypes.Subject,
        CustomClaimTypes.JwtId,
        CustomClaimTypes.Issuer,
        CustomClaimTypes.Audience,
        CustomClaimTypes.IssuedAt,
        CustomClaimTypes.Expiration,
        CustomClaimTypes.NotBefore,
        CustomClaimTypes.Role,
        CustomClaimTypes.Name,
        CustomClaimTypes.EmailVerified,
        CustomClaimTypes.AccessVersion,
        CustomClaimTypes.SessionId,
    }.ToFrozenSet(StringComparer.Ordinal);
}
