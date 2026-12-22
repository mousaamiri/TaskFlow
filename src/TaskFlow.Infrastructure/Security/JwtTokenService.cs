using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using TaskFlow.Application.Abstractions;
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
            Claims = new Dictionary<string, object>
            {
                ["sub"] = subject.UserId.ToString(),
                ["jti"] = Guid.NewGuid().ToString("N"),
            },
        };

        var token = _handler.CreateToken(descriptor);
        return new AccessToken(token, expiresAtUtc);
    }
}
