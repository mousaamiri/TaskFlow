using System.Security.Claims;
using TaskFlow.Application.Common.Security;

namespace TaskFlow.Application.Tests.Common.Security;

public class AccessVersionClaimValidatorTests
{
    [Theory]
    [InlineData("1", 1L)]
    [InlineData("42", 42L)]
    [InlineData("9223372036854775807", long.MaxValue)]
    public void TryRead_accepts_a_single_canonical_positive_version(string raw, long expected)
    {
        var principal = PrincipalWith(raw);

        var accepted = AccessVersionClaimValidator.TryRead(principal, out var version);

        Assert.True(accepted);
        Assert.Equal(expected, version);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(" 1")]
    [InlineData("1 ")]
    [InlineData("+1")]
    [InlineData("-1")]
    [InlineData("0")]
    [InlineData("01")]
    [InlineData("1.0")]
    [InlineData("1e2")]
    [InlineData("abc")]
    [InlineData("9223372036854775808")]
    [InlineData("99999999999999999999999")]
    public void TryRead_rejects_non_canonical_or_out_of_range_values(string raw)
    {
        var principal = PrincipalWith(raw);

        var accepted = AccessVersionClaimValidator.TryRead(principal, out var version);

        Assert.False(accepted);
        Assert.Equal(0, version);
    }

    [Fact]
    public void TryRead_rejects_a_null_principal()
    {
        Assert.False(AccessVersionClaimValidator.TryRead(null, out var version));
        Assert.Equal(0, version);
    }

    [Fact]
    public void TryRead_rejects_a_missing_claim()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity([], "Test"));

        Assert.False(AccessVersionClaimValidator.TryRead(principal, out var version));
        Assert.Equal(0, version);
    }

    [Fact]
    public void TryRead_rejects_duplicate_claims()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim(CustomClaimTypes.AccessVersion, "1"),
                new Claim(CustomClaimTypes.AccessVersion, "2"),
            ],
            "Test"));

        Assert.False(AccessVersionClaimValidator.TryRead(principal, out var version));
        Assert.Equal(0, version);
    }

    [Fact]
    public void AccessVersion_is_reserved_and_not_in_claim_allowlists()
    {
        Assert.DoesNotContain(ClaimPolicy.ApprovedClaimTypes, type => type == CustomClaimTypes.AccessVersion);
        Assert.DoesNotContain(ClaimPolicy.ExposedClaimTypes, type => type == CustomClaimTypes.AccessVersion);
        Assert.Contains(ClaimPolicy.ReservedClaimTypes, type => type == CustomClaimTypes.AccessVersion);
        Assert.Empty(ClaimPolicy.UserClaimAllowlist.Intersect(ClaimPolicy.ReservedClaimTypes));
        Assert.Empty(ClaimPolicy.RoleClaimAllowlist.Intersect(ClaimPolicy.ReservedClaimTypes));
    }

    private static ClaimsPrincipal PrincipalWith(string raw) =>
        new(new ClaimsIdentity(
            [new Claim(CustomClaimTypes.AccessVersion, raw)],
            "Test"));
}
