using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using TaskFlow.API.Tests.Infrastructure;
using TaskFlow.Application.Contracts;
using TaskFlow.Infrastructure.Security;

namespace TaskFlow.API.Tests;

public sealed class JwtTokenServiceTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

    private static JwtTokenService CreateSut(JwtOptions? options = null) =>
        new(Options.Create(options ?? JwtTestConfiguration.CreateValidOptions()), new FixedTimeProvider(FixedNow));

    [Fact]
    public void Generate_signs_an_rs256_token_with_the_active_key()
    {
        var userId = Guid.NewGuid();

        var accessToken = CreateSut().Generate(new TokenSubject(userId));

        var jwt = new JsonWebTokenHandler().ReadJsonWebToken(accessToken.Token);
        Assert.Equal("RS256", jwt.Alg);
        Assert.Equal(JwtTestConfiguration.Kid, jwt.Kid);
        Assert.Equal(JwtTestConfiguration.Issuer, jwt.Issuer);
        Assert.Contains(JwtTestConfiguration.Audience, jwt.Audiences);
        Assert.Equal(userId.ToString(), jwt.Subject);
        Assert.False(string.IsNullOrWhiteSpace(jwt.Id));
    }

    [Fact]
    public void Generate_sets_issued_at_expiration_and_lifetime()
    {
        var accessToken = CreateSut().Generate(new TokenSubject(Guid.NewGuid()));

        var jwt = new JsonWebTokenHandler().ReadJsonWebToken(accessToken.Token);
        Assert.Equal(FixedNow.UtcDateTime, jwt.IssuedAt);
        Assert.Equal(FixedNow.UtcDateTime, jwt.ValidFrom);
        Assert.Equal(FixedNow.AddSeconds(JwtTestConfiguration.LifetimeSeconds).UtcDateTime, jwt.ValidTo);
        Assert.Equal(TimeSpan.FromSeconds(JwtTestConfiguration.LifetimeSeconds), jwt.ValidTo - jwt.IssuedAt);
        Assert.Equal(FixedNow.AddSeconds(JwtTestConfiguration.LifetimeSeconds), accessToken.ExpiresAtUtc);
    }

    [Fact]
    public void Generate_uses_a_unique_jti_for_each_token()
    {
        var userId = Guid.NewGuid();
        var sut = CreateSut();

        var first = new JsonWebTokenHandler().ReadJsonWebToken(sut.Generate(new TokenSubject(userId)).Token);
        var second = new JsonWebTokenHandler().ReadJsonWebToken(sut.Generate(new TokenSubject(userId)).Token);

        Assert.Equal(userId.ToString(), first.Subject);
        Assert.Equal(userId.ToString(), second.Subject);
        Assert.NotEqual(first.Id, second.Id);
    }

    [Fact]
    public void Generate_does_not_embed_profile_or_authorization_claims()
    {
        var accessToken = CreateSut().Generate(new TokenSubject(Guid.NewGuid()));

        var jwt = new JsonWebTokenHandler().ReadJsonWebToken(accessToken.Token);
        var claimTypes = jwt.Claims.Select(claim => claim.Type).ToArray();
        Assert.DoesNotContain("email", claimTypes, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("name", claimTypes, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("role", claimTypes, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("accessVersion", claimTypes, StringComparer.OrdinalIgnoreCase);
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
