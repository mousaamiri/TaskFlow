using System.Security.Claims;
using TaskFlow.Application.Common.Security;

namespace TaskFlow.Application.Tests.Common.Security;

public class SessionIdClaimValidatorTests
{
    [Fact]
    public void TryRead_accepts_a_single_canonical_guid()
    {
        var sessionId = Guid.NewGuid();
        var principal = PrincipalWith(sessionId.ToString("N"));

        var accepted = SessionIdClaimValidator.TryRead(principal, out var parsed);

        Assert.True(accepted);
        Assert.Equal(sessionId, parsed);
    }

    [Fact]
    public void TryRead_rejects_a_null_principal()
    {
        Assert.False(SessionIdClaimValidator.TryRead(null, out var parsed));
        Assert.Equal(Guid.Empty, parsed);
    }

    [Fact]
    public void TryRead_rejects_a_missing_claim()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity([], "Test"));

        Assert.False(SessionIdClaimValidator.TryRead(principal, out var parsed));
        Assert.Equal(Guid.Empty, parsed);
    }

    [Fact]
    public void TryRead_rejects_duplicate_claims()
    {
        var principal = PrincipalWith(Guid.NewGuid().ToString("N"), Guid.NewGuid().ToString("N"));

        Assert.False(SessionIdClaimValidator.TryRead(principal, out _));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-guid")]
    [InlineData("00000000000000000000000000000000")]
    [InlineData("00000000-0000-0000-0000-000000000001")]
    public void TryParse_rejects_non_canonical_or_empty_values(string raw)
    {
        Assert.False(SessionIdClaimValidator.TryParse(raw, out var parsed));
        Assert.Equal(Guid.Empty, parsed);
    }

    private static ClaimsPrincipal PrincipalWith(params string[] values) =>
        new(new ClaimsIdentity(
            values.Select(value => new Claim(CustomClaimTypes.SessionId, value)),
            "Test"));
}
