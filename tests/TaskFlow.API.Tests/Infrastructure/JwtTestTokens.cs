using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace TaskFlow.API.Tests.Infrastructure;

/// <summary>
/// Crafts signed JWTs for the API tests. Valid tokens use the shared test key; the negative helpers
/// deliberately break one validation rule at a time.
/// </summary>
internal static class JwtTestTokens
{
    public const string Malformed = "not-a-jwt";

    private static readonly JsonWebTokenHandler Handler = new();

    public static string CreateValid(Guid userId, long accessVersion = 1, Guid? sessionId = null)
    {
        var now = DateTimeOffset.UtcNow;
        return Create(
            ClaimsForUser(userId, accessVersion, sessionId ?? Guid.NewGuid()),
            JwtTestConfiguration.Issuer,
            JwtTestConfiguration.Audience,
            JwtTestConfiguration.CreateSigningKey(),
            SecurityAlgorithms.RsaSha256,
            now,
            now.AddSeconds(JwtTestConfiguration.LifetimeSeconds));
    }

    public static string CreateWithClaims(
        Guid userId,
        IReadOnlyDictionary<string, object> extraClaims,
        long accessVersion = 1,
        Guid? sessionId = null)
    {
        var now = DateTimeOffset.UtcNow;
        var claims = ClaimsForUser(userId, accessVersion, sessionId ?? Guid.NewGuid());
        foreach (var (type, value) in extraClaims)
        {
            claims[type] = value;
        }

        return Create(
            claims,
            JwtTestConfiguration.Issuer,
            JwtTestConfiguration.Audience,
            JwtTestConfiguration.CreateSigningKey(),
            SecurityAlgorithms.RsaSha256,
            now,
            now.AddSeconds(JwtTestConfiguration.LifetimeSeconds));
    }

    public static string CreateWithoutSessionId(Guid userId)
    {
        var now = DateTimeOffset.UtcNow;
        return Create(
            ClaimsForUser(userId, 1, sessionId: null),
            JwtTestConfiguration.Issuer,
            JwtTestConfiguration.Audience,
            JwtTestConfiguration.CreateSigningKey(),
            SecurityAlgorithms.RsaSha256,
            now,
            now.AddSeconds(JwtTestConfiguration.LifetimeSeconds));
    }

    public static string CreateWithoutAccessVersion(Guid userId)
    {
        var claims = ClaimsForUser(userId);
        claims.Remove("access_version");
        var now = DateTimeOffset.UtcNow;
        return Create(
            claims,
            JwtTestConfiguration.Issuer,
            JwtTestConfiguration.Audience,
            JwtTestConfiguration.CreateSigningKey(),
            SecurityAlgorithms.RsaSha256,
            now,
            now.AddSeconds(JwtTestConfiguration.LifetimeSeconds));
    }

    public static string CreateWithAccessVersionValue(Guid userId, object value)
    {
        var claims = ClaimsForUser(userId);
        claims["access_version"] = value;
        var now = DateTimeOffset.UtcNow;
        return Create(
            claims,
            JwtTestConfiguration.Issuer,
            JwtTestConfiguration.Audience,
            JwtTestConfiguration.CreateSigningKey(),
            SecurityAlgorithms.RsaSha256,
            now,
            now.AddSeconds(JwtTestConfiguration.LifetimeSeconds));
    }

    public static string CreateWithDuplicateAccessVersion(Guid userId)
    {
        var claims = ClaimsForUser(userId);
        claims["access_version"] = new[] { "1", "2" };
        var now = DateTimeOffset.UtcNow;
        return Create(
            claims,
            JwtTestConfiguration.Issuer,
            JwtTestConfiguration.Audience,
            JwtTestConfiguration.CreateSigningKey(),
            SecurityAlgorithms.RsaSha256,
            now,
            now.AddSeconds(JwtTestConfiguration.LifetimeSeconds));
    }

    public static string CreateWithIssuer(Guid userId, string issuer)
    {
        var now = DateTimeOffset.UtcNow;
        return Create(
            ClaimsForUser(userId),
            issuer,
            JwtTestConfiguration.Audience,
            JwtTestConfiguration.CreateSigningKey(),
            SecurityAlgorithms.RsaSha256,
            now,
            now.AddSeconds(JwtTestConfiguration.LifetimeSeconds));
    }

    public static string CreateWithAudience(Guid userId, string audience)
    {
        var now = DateTimeOffset.UtcNow;
        return Create(
            ClaimsForUser(userId),
            JwtTestConfiguration.Issuer,
            audience,
            JwtTestConfiguration.CreateSigningKey(),
            SecurityAlgorithms.RsaSha256,
            now,
            now.AddSeconds(JwtTestConfiguration.LifetimeSeconds));
    }

    public static string CreateWithExpiration(
        Guid userId,
        DateTimeOffset issuedAt,
        DateTimeOffset expires,
        long accessVersion = 1,
        Guid? sessionId = null)
    {
        return Create(
            ClaimsForUser(userId, accessVersion, sessionId ?? Guid.NewGuid()),
            JwtTestConfiguration.Issuer,
            JwtTestConfiguration.Audience,
            JwtTestConfiguration.CreateSigningKey(),
            SecurityAlgorithms.RsaSha256,
            issuedAt,
            expires);
    }

    public static string CreateExpired(Guid userId)
    {
        var now = DateTimeOffset.UtcNow;
        return Create(
            ClaimsForUser(userId),
            JwtTestConfiguration.Issuer,
            JwtTestConfiguration.Audience,
            JwtTestConfiguration.CreateSigningKey(),
            SecurityAlgorithms.RsaSha256,
            now.AddHours(-2),
            now.AddHours(-1));
    }

    public static string CreateWithoutExpiration(Guid userId)
    {
        var now = DateTimeOffset.UtcNow;
        var header = Base64UrlEncoder.Encode(JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["alg"] = SecurityAlgorithms.RsaSha256,
            ["kid"] = JwtTestConfiguration.Kid,
            ["typ"] = "JWT",
        }));
        var payload = Base64UrlEncoder.Encode(JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["iss"] = JwtTestConfiguration.Issuer,
            ["aud"] = JwtTestConfiguration.Audience,
            ["iat"] = now.ToUnixTimeSeconds(),
            ["sub"] = userId.ToString(),
            ["jti"] = Guid.NewGuid().ToString("N"),
        }));
        var signingInput = $"{header}.{payload}";
        using var rsa = RSA.Create();
        rsa.ImportFromPem(JwtTestConfiguration.PrivateKeyPem);
        var signature = rsa.SignData(
            Encoding.UTF8.GetBytes(signingInput),
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        return $"{signingInput}.{Base64UrlEncoder.Encode(signature)}";
    }

    public static string CreateWithoutSubject()
    {
        var now = DateTimeOffset.UtcNow;
        return Create(
            ClaimsForUser(null),
            JwtTestConfiguration.Issuer,
            JwtTestConfiguration.Audience,
            JwtTestConfiguration.CreateSigningKey(),
            SecurityAlgorithms.RsaSha256,
            now,
            now.AddSeconds(JwtTestConfiguration.LifetimeSeconds));
    }

    public static string CreateWithSubject(string? subject)
    {
        var now = DateTimeOffset.UtcNow;
        return Create(
            ClaimsForSubject(subject),
            JwtTestConfiguration.Issuer,
            JwtTestConfiguration.Audience,
            JwtTestConfiguration.CreateSigningKey(),
            SecurityAlgorithms.RsaSha256,
            now,
            now.AddSeconds(JwtTestConfiguration.LifetimeSeconds));
    }

    public static string CreateWithDuplicateSubject(Guid userId)
    {
        var now = DateTimeOffset.UtcNow;
        var claims = ClaimsForUser(null);
        claims["sub"] = new[] { userId.ToString(), Guid.NewGuid().ToString() };
        return Create(
            claims,
            JwtTestConfiguration.Issuer,
            JwtTestConfiguration.Audience,
            JwtTestConfiguration.CreateSigningKey(),
            SecurityAlgorithms.RsaSha256,
            now,
            now.AddSeconds(JwtTestConfiguration.LifetimeSeconds));
    }

    public static string CreateSignedWithOtherKey(Guid userId)
    {
        var now = DateTimeOffset.UtcNow;
        using var other = RSA.Create(2048);
        var key = new RsaSecurityKey(other) { KeyId = JwtTestConfiguration.Kid };
        return Create(
            ClaimsForUser(userId),
            JwtTestConfiguration.Issuer,
            JwtTestConfiguration.Audience,
            key,
            SecurityAlgorithms.RsaSha256,
            now,
            now.AddSeconds(JwtTestConfiguration.LifetimeSeconds));
    }

    public static string CreateHs256(Guid userId)
    {
        var now = DateTimeOffset.UtcNow;
        var key = new SymmetricSecurityKey(
            Encoding.UTF8.GetBytes("taskflow-tests-only-symmetric-signing-secret-0123456789"));
        return Create(
            ClaimsForUser(userId),
            JwtTestConfiguration.Issuer,
            JwtTestConfiguration.Audience,
            key,
            SecurityAlgorithms.HmacSha256,
            now,
            now.AddSeconds(JwtTestConfiguration.LifetimeSeconds));
    }

    public static string CreateTampered(Guid userId)
    {
        var parts = CreateValid(userId).Split('.');
        var signature = parts[2].ToCharArray();
        var middle = signature.Length / 2;
        signature[middle] = signature[middle] == 'A' ? 'B' : 'A';
        parts[2] = new string(signature);
        return string.Join('.', parts);
    }

    private static Dictionary<string, object> ClaimsForUser(Guid? userId)
    {
        return ClaimsForUser(userId, 1, null);
    }

    private static Dictionary<string, object> ClaimsForUser(Guid? userId, long accessVersion, Guid? sessionId = null)
    {
        var claims = new Dictionary<string, object>
        {
            ["jti"] = Guid.NewGuid().ToString("N"),
            ["access_version"] = accessVersion.ToString(CultureInfo.InvariantCulture),
        };
        if (sessionId is not null)
        {
            claims["sid"] = sessionId.Value.ToString("N");
        }
        if (userId is not null)
        {
            claims["sub"] = userId.Value.ToString();
        }

        return claims;
    }

    private static Dictionary<string, object> ClaimsForSubject(string? subject)
    {
        var claims = new Dictionary<string, object>
        {
            ["jti"] = Guid.NewGuid().ToString("N"),
        };
        if (subject is not null)
        {
            claims["sub"] = subject;
        }

        return claims;
    }

    private static string Create(
        Dictionary<string, object> claims,
        string issuer,
        string audience,
        SecurityKey signingKey,
        string algorithm,
        DateTimeOffset issuedAt,
        DateTimeOffset? expires)
    {
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            NotBefore = issuedAt.UtcDateTime,
            IssuedAt = issuedAt.UtcDateTime,
            Expires = expires?.UtcDateTime,
            SigningCredentials = new SigningCredentials(signingKey, algorithm),
            TokenType = "JWT",
            Claims = claims,
        };

        return Handler.CreateToken(descriptor);
    }
}
