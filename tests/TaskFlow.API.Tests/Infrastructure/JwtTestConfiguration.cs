using System.Globalization;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using TaskFlow.Application.Common.Security;
using TaskFlow.Infrastructure.Security;

namespace TaskFlow.API.Tests.Infrastructure;

/// <summary>
/// Supplies an ephemeral, test-only RSA key and the JWT settings the API validates on startup.
/// No real secrets are used; the key lives only in memory for the test process.
/// </summary>
internal static class JwtTestConfiguration
{
    public const string Issuer = "TaskFlow";
    public const string Audience = "TaskFlow.API";
    public const string Kid = "test-key-1";
    public const int LifetimeSeconds = 600;
    public const int ClockSkewSeconds = 30;

    private static readonly RSA SigningRsa = RSA.Create(2048);

    public static string PrivateKeyPem { get; } = SigningRsa.ExportPkcs8PrivateKeyPem();

    public static string PublicKeyPem { get; } = SigningRsa.ExportSubjectPublicKeyInfoPem();

    public static RsaSecurityKey CreateSigningKey(string? kid = null) =>
        new(SigningRsa) { KeyId = kid ?? Kid };

    public static void Apply(IWebHostBuilder builder)
    {
        builder.ConfigureAppConfiguration((_, configuration) =>
            configuration.AddInMemoryCollection(Settings()));
    }

    public static Dictionary<string, string?> Settings() => new()
    {
        ["Jwt:Issuer"] = Issuer,
        ["Jwt:Audience"] = Audience,
        ["Jwt:AccessTokenLifetimeSeconds"] = LifetimeSeconds.ToString(CultureInfo.InvariantCulture),
        ["Jwt:ClockSkewSeconds"] = ClockSkewSeconds.ToString(CultureInfo.InvariantCulture),
        ["Jwt:ActiveKeyId"] = Kid,
        ["Jwt:MapInboundClaims"] = "false",
        ["Jwt:NameClaimType"] = CustomClaimTypes.Name,
        ["Jwt:RoleClaimType"] = CustomClaimTypes.Role,
        ["Jwt:IncludeErrorDetails"] = "false",
        ["Jwt:SigningKeys:0:Kid"] = Kid,
        ["Jwt:SigningKeys:0:Algorithm"] = "RS256",
        ["Jwt:SigningKeys:0:PrivateKeyPem"] = PrivateKeyPem,
        ["Jwt:SigningKeys:0:PublicKeyPem"] = PublicKeyPem,
        ["Jwt:SigningKeys:0:IsActive"] = "true",
    };

    public static JwtOptions CreateValidOptions() => new()
    {
        Issuer = Issuer,
        Audience = Audience,
        AccessTokenLifetimeSeconds = LifetimeSeconds,
        ClockSkewSeconds = ClockSkewSeconds,
        ActiveKeyId = Kid,
        MapInboundClaims = false,
        NameClaimType = CustomClaimTypes.Name,
        RoleClaimType = CustomClaimTypes.Role,
        IncludeErrorDetails = false,
        SigningKeys = [CreateSigningKeyOptions()],
    };

    public static JwtSigningKey CreateSigningKeyOptions(
        string? kid = null,
        bool isActive = true,
        string algorithm = "RS256",
        string? privateKeyPem = null,
        string? publicKeyPem = null) => new()
        {
            Kid = kid ?? Kid,
            Algorithm = algorithm,
            PrivateKeyPem = privateKeyPem ?? PrivateKeyPem,
            PublicKeyPem = publicKeyPem ?? PublicKeyPem,
            IsActive = isActive,
        };
}
