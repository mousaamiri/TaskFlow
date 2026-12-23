using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using TaskFlow.API.Tests.Infrastructure;
using TaskFlow.Application.Common.Security;
using TaskFlow.Application.Contracts;
using TaskFlow.Infrastructure.Security;

namespace TaskFlow.API.Tests;

public sealed class JwtTokenServiceTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

    private static JwtTokenService CreateSut(JwtOptions? options = null) =>
        new(Options.Create(options ?? JwtTestConfiguration.CreateValidOptions()), new FixedTimeProvider(FixedNow));

    private static JsonWebToken Read(string token) => new JsonWebTokenHandler().ReadJsonWebToken(token);

    private static string[] Values(JsonWebToken jwt, string type) =>
        jwt.Claims.Where(claim => claim.Type == type).Select(claim => claim.Value).ToArray();

    [Fact]
    public void Generate_signs_an_rs256_token_with_the_active_key()
    {
        var userId = Guid.NewGuid();

        var accessToken = CreateSut().Generate(new TokenSubject(userId, 1, [], []));

        var jwt = Read(accessToken.Token);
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
        var accessToken = CreateSut().Generate(new TokenSubject(Guid.NewGuid(), 1, [], []));

        var jwt = Read(accessToken.Token);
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

        var first = Read(sut.Generate(new TokenSubject(userId, 1, [], [])).Token);
        var second = Read(sut.Generate(new TokenSubject(userId, 1, [], [])).Token);

        Assert.Equal(userId.ToString(), first.Subject);
        Assert.Equal(userId.ToString(), second.Subject);
        Assert.NotEqual(first.Id, second.Id);
    }

    [Fact]
    public void Generate_includes_role_memberships_and_approved_claims()
    {
        var userId = Guid.NewGuid();
        var subject = new TokenSubject(
            userId,
            1,
            ["Employee", "Viewer"],
            [
                new UserClaim(CustomClaimTypes.Department, "Engineering"),
                new UserClaim(CustomClaimTypes.OrganizationalScope, "Internal"),
                new UserClaim(CustomClaimTypes.EmailVerified, "true"),
                new UserClaim(CustomClaimTypes.Name, "demo-user"),
            ]);

        var jwt = Read(CreateSut().Generate(subject).Token);

        Assert.Equal(["Employee", "Viewer"], Values(jwt, CustomClaimTypes.Role));
        Assert.Equal(["Engineering"], Values(jwt, CustomClaimTypes.Department));
        Assert.Equal(["Internal"], Values(jwt, CustomClaimTypes.OrganizationalScope));
        Assert.Equal(["true"], Values(jwt, CustomClaimTypes.EmailVerified));
        Assert.Equal(["demo-user"], Values(jwt, CustomClaimTypes.Name));
    }

    [Fact]
    public void Generate_preserves_multiple_values_for_the_same_claim_type()
    {
        var subject = new TokenSubject(
            Guid.NewGuid(),
            1,
            [],
            [
                new UserClaim(CustomClaimTypes.TeamCategory, "Backend"),
                new UserClaim(CustomClaimTypes.TeamCategory, "Platform"),
            ]);

        var jwt = Read(CreateSut().Generate(subject).Token);

        Assert.Equal(["Backend", "Platform"], Values(jwt, CustomClaimTypes.TeamCategory));
    }

    [Fact]
    public void Generate_deduplicates_claims_with_the_same_type_and_value()
    {
        var subject = new TokenSubject(
            Guid.NewGuid(),
            1,
            ["Employee", "Employee"],
            [
                new UserClaim(CustomClaimTypes.Department, "Engineering"),
                new UserClaim(CustomClaimTypes.Department, "Engineering"),
            ]);

        var jwt = Read(CreateSut().Generate(subject).Token);

        Assert.Equal(["Employee"], Values(jwt, CustomClaimTypes.Role));
        Assert.Equal(["Engineering"], Values(jwt, CustomClaimTypes.Department));
    }

    [Fact]
    public void Generate_does_not_emit_roles_when_none_are_given()
    {
        var jwt = Read(CreateSut().Generate(new TokenSubject(Guid.NewGuid(), 1, [], [])).Token);

        Assert.Empty(Values(jwt, CustomClaimTypes.Role));
    }

    [Fact]
    public void Generate_emits_the_access_version_from_the_subject_as_a_single_canonical_claim()
    {
        var jwt = Read(CreateSut().Generate(new TokenSubject(Guid.NewGuid(), 42, [], [])).Token);

        Assert.Equal(["42"], Values(jwt, CustomClaimTypes.AccessVersion));
    }

    [Fact]
    public void Generate_emits_the_session_id_from_the_subject_as_a_single_canonical_claim()
    {
        var sessionId = Guid.NewGuid();

        var jwt = Read(CreateSut().Generate(new TokenSubject(Guid.NewGuid(), 1, [], [], sessionId)).Token);

        Assert.Equal([sessionId.ToString("N")], Values(jwt, CustomClaimTypes.SessionId));
    }

    [Fact]
    public void Generate_does_not_allow_claims_to_override_issuer_controlled_values()
    {
        var userId = Guid.NewGuid();
        var sessionId = Guid.NewGuid();
        var subject = new TokenSubject(
            userId,
            7,
            ["Employee"],
            [
                new UserClaim(CustomClaimTypes.Subject, Guid.NewGuid().ToString()),
                new UserClaim(CustomClaimTypes.JwtId, "forged"),
                new UserClaim(CustomClaimTypes.Issuer, "OtherIssuer"),
                new UserClaim(CustomClaimTypes.Audience, "OtherAudience"),
                new UserClaim(CustomClaimTypes.Expiration, "9999999999"),
                new UserClaim(CustomClaimTypes.NotBefore, "0"),
                new UserClaim(CustomClaimTypes.IssuedAt, "0"),
                new UserClaim(CustomClaimTypes.Role, "SuperAdmin"),
                new UserClaim(CustomClaimTypes.AccessVersion, "999"),
                new UserClaim(CustomClaimTypes.SessionId, "forged"),
            ],
            sessionId);

        var jwt = Read(CreateSut().Generate(subject).Token);

        Assert.Equal(userId.ToString(), jwt.Subject);
        Assert.Equal(JwtTestConfiguration.Issuer, jwt.Issuer);
        Assert.Contains(JwtTestConfiguration.Audience, jwt.Audiences);
        Assert.Equal(FixedNow.AddSeconds(JwtTestConfiguration.LifetimeSeconds).UtcDateTime, jwt.ValidTo);
        Assert.Equal(["Employee"], Values(jwt, CustomClaimTypes.Role));
        // A forged persisted claim can never override the issuer-controlled access version.
        Assert.Equal(["7"], Values(jwt, CustomClaimTypes.AccessVersion));
        Assert.Equal([sessionId.ToString("N")], Values(jwt, CustomClaimTypes.SessionId));
        Assert.NotEqual("forged", jwt.Id);
    }

    [Fact]
    public void Generate_excludes_unapproved_and_sensitive_claim_types()
    {
        var subject = new TokenSubject(
            Guid.NewGuid(),
            1,
            [],
            [
                new UserClaim(CustomClaimTypes.Department, "Engineering"),
                new UserClaim("security_stamp", "stamp"),
                new UserClaim("email", "user@example.com"),
                new UserClaim("password_hash", "hash"),
                new UserClaim("refresh_token", "token"),
            ]);

        var jwt = Read(CreateSut().Generate(subject).Token);

        var claimTypes = jwt.Claims.Select(claim => claim.Type).ToArray();
        Assert.Contains(CustomClaimTypes.Department, claimTypes);
        Assert.DoesNotContain("security_stamp", claimTypes);
        Assert.DoesNotContain("email", claimTypes);
        Assert.DoesNotContain("password_hash", claimTypes);
        Assert.DoesNotContain("refresh_token", claimTypes);
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
