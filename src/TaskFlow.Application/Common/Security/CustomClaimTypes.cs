namespace TaskFlow.Application.Common.Security;

/// <summary>
/// Centralized claim type names used across authentication, token issuance and the current-user adapter.
/// Raw JWT claim names are used consistently because inbound claim mapping is disabled.
/// </summary>
public static class CustomClaimTypes
{
    // Standard JWT claims. Issuer and token infrastructure own these values.
    public const string Subject = "sub";
    public const string JwtId = "jti";
    public const string Issuer = "iss";
    public const string Audience = "aud";
    public const string IssuedAt = "iat";
    public const string Expiration = "exp";
    public const string NotBefore = "nbf";

    // Identity-related claims.
    public const string Name = "name";
    public const string Role = "role";

    // User-specific claims persisted in AspNetUserClaims.
    public const string Department = "department";
    public const string EmployeeCode = "employee_code";

    // Role-specific claims persisted in AspNetRoleClaims.
    public const string OrganizationalScope = "organizational_scope";
    public const string TeamCategory = "team_category";

    // Application-generated custom claim derived from trusted server-side state.
    public const string EmailVerified = "email_verified";

    // Issuer-controlled freshness version introduced in Phase 08; persisted claims may never override it.
    public const string AccessVersion = "access_version";

    // Issuer-controlled session identifier introduced in Phase 09; persisted claims may never override it.
    public const string SessionId = "sid";
}
