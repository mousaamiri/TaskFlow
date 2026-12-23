using System.Globalization;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Common.Security;
using TaskFlow.Application.Contracts;

namespace TaskFlow.Infrastructure.Security;

internal sealed class JwtTokenService(IOptions<JwtOptions> options, TimeProvider timeProvider) : ITokenService
{
    private readonly JwtOptions _options = options.Value;
    private readonly JsonWebTokenHandler _handler = new();

    public AccessToken Generate(TokenSubject subject)
    {
        var activeKey = _options.SigningKeys.Single(key => key.IsActive && key.Kid == _options.ActiveKeyId);
        var now = timeProvider.GetUtcNow();
        var expiresAtUtc = now.AddSeconds(_options.AccessTokenLifetimeSeconds);
        var signingCredentials = new SigningCredentials(
            JwtKeyMaterial.CreateSigningKey(activeKey), SecurityAlgorithms.RsaSha256);

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = _options.Issuer,
            Audience = _options.Audience,
            NotBefore = now.UtcDateTime,
            IssuedAt = now.UtcDateTime,
            Expires = expiresAtUtc.UtcDateTime,
            TokenType = "JWT",
            SigningCredentials = signingCredentials,
            Claims = BuildClaims(subject),
        };

        var token = _handler.CreateToken(descriptor);
        return new AccessToken(token, expiresAtUtc);
    }

    private static Dictionary<string, object> BuildClaims(TokenSubject subject)
    {
        var claims = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            [CustomClaimTypes.Subject] = subject.UserId.ToString(),
            [CustomClaimTypes.JwtId] = Guid.NewGuid().ToString("N"),
            [CustomClaimTypes.AccessVersion] = subject.AccessVersion.ToString(CultureInfo.InvariantCulture),
            [CustomClaimTypes.SessionId] = subject.SessionId.ToString("N"),
        };

        var roles = subject.Roles
            .Where(role => !string.IsNullOrWhiteSpace(role))
            .Select(role => role.Trim())
            .Distinct(StringComparer.Ordinal)
            .OrderBy(role => role, StringComparer.Ordinal)
            .ToArray();
        if (roles.Length > 0)
        {
            claims[CustomClaimTypes.Role] = roles;
        }

        // Only approved, non-security-critical claim types are copied; the token generator owns the
        // subject, token metadata and role membership, so a claim cannot override them.
        foreach (var group in subject.Claims
            .Where(claim => ClaimPolicy.ApprovedClaimTypes.Contains(claim.Type))
            .GroupBy(claim => claim.Type, StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal))
        {
            var values = group
                .Select(claim => claim.Value)
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Distinct(StringComparer.Ordinal)
                .OrderBy(value => value, StringComparer.Ordinal)
                .ToArray();

            if (values.Length == 0)
            {
                continue;
            }

            claims[group.Key] = values.Length == 1 ? (object)values[0] : values;
        }

        return claims;
    }
}
