using TaskFlow.Application.Common.Security;

namespace TaskFlow.Infrastructure.Security;

internal sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    public string Issuer { get; set; } = string.Empty;
    public string Audience { get; set; } = string.Empty;
    public int AccessTokenLifetimeSeconds { get; set; } = 600;
    public int ClockSkewSeconds { get; set; } = 30;
    public string ActiveKeyId { get; set; } = string.Empty;
    public bool MapInboundClaims { get; set; } = false;
    public string NameClaimType { get; set; } = CustomClaimTypes.Name;
    public string RoleClaimType { get; set; } = CustomClaimTypes.Role;
    public bool IncludeErrorDetails { get; set; } = false;
    public List<JwtSigningKey> SigningKeys { get; set; } = [];
}
