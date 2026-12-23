using Microsoft.Extensions.Options;
using TaskFlow.API.Authentication;
using TaskFlow.Infrastructure.Security;

namespace TaskFlow.API.Tests;

public sealed class RefreshOptionsValidatorTests
{
    private static ValidateOptionsResult Validate(RefreshOptions options) =>
        new RefreshOptionsValidator().Validate(null, options);

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(31)]
    public void Rejects_family_lifetime_outside_the_allowed_range(int days)
    {
        var result = Validate(new RefreshOptions { FamilyAbsoluteLifetimeDays = days });

        Assert.True(result.Failed);
        Assert.Contains("Refresh:FamilyAbsoluteLifetimeDays", result.FailureMessage, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(14)]
    [InlineData(30)]
    public void Accepts_family_lifetime_within_the_allowed_range(int days)
    {
        Assert.True(Validate(new RefreshOptions { FamilyAbsoluteLifetimeDays = days }).Succeeded);
    }

    [Fact]
    public void Refresh_cookie_rejects_secure_disabled()
    {
        var result = new RefreshCookieOptionsValidator().Validate(
            null,
            new RefreshCookieOptions { Secure = false });

        Assert.True(result.Failed);
        Assert.Contains("RefreshCookie:Secure must be true", result.FailureMessage, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/api")]
    [InlineData("api/auth")]
    public void Refresh_cookie_rejects_an_unscoped_path(string path)
    {
        var result = new RefreshCookieOptionsValidator().Validate(
            null,
            new RefreshCookieOptions { Path = path });

        Assert.True(result.Failed);
        Assert.Contains("RefreshCookie:Path", result.FailureMessage, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Unspecified")]
    [InlineData("Bogus")]
    public void Refresh_cookie_rejects_an_unsupported_same_site(string sameSite)
    {
        var result = new RefreshCookieOptionsValidator().Validate(
            null,
            new RefreshCookieOptions { SameSite = sameSite });

        Assert.True(result.Failed);
        Assert.Contains("RefreshCookie:SameSite", result.FailureMessage, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Lax")]
    [InlineData("Strict")]
    [InlineData("None")]
    public void Refresh_cookie_accepts_supported_same_site_values(string sameSite)
    {
        Assert.True(new RefreshCookieOptionsValidator().Validate(
            null,
            new RefreshCookieOptions { SameSite = sameSite }).Succeeded);
    }

    [Theory]
    [InlineData("https://app.example.com/path")]
    [InlineData("https://app.example.com?x=1")]
    [InlineData("https://app.example.com#frag")]
    [InlineData("https://user:pass@app.example.com")]
    [InlineData("http://app.example.com")]
    [InlineData("https://*.example.com")]
    [InlineData("https://app.example.com/")]
    public void Cors_rejects_origins_that_are_not_a_bare_https_authority(string origin)
    {
        var result = new CorsOptionsValidator().Validate(
            null,
            new CorsOptions { AllowedOrigins = [origin] });

        Assert.True(result.Failed);
    }

    [Theory]
    [InlineData("https://app.example.com")]
    [InlineData("https://app.example.com:8443")]
    public void Cors_accepts_a_bare_https_origin(string origin)
    {
        Assert.True(new CorsOptionsValidator().Validate(
            null,
            new CorsOptions { AllowedOrigins = [origin] }).Succeeded);
    }

    [Fact]
    public void Hasher_creates_a_32_byte_opaque_token_that_round_trips_to_a_sha256_digest()
    {
        var raw = RefreshTokenHasher.CreateRawToken();

        Assert.Equal(43, raw.Length);
        var decoded = System.Buffers.Text.Base64Url.DecodeFromChars(raw);
        Assert.Equal(32, decoded.Length);
        Assert.True(RefreshTokenHasher.TryHash(raw, out var hash));
        Assert.Equal(System.Security.Cryptography.SHA256.HashData(decoded), hash);
        Assert.NotEqual(raw, Convert.ToBase64String(hash));
    }

    [Fact]
    public void Hasher_produces_distinct_tokens()
    {
        Assert.NotEqual(RefreshTokenHasher.CreateRawToken(), RefreshTokenHasher.CreateRawToken());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-token")]
    public void Hasher_rejects_missing_or_malformed_tokens(string? raw)
    {
        Assert.False(RefreshTokenHasher.TryHash(raw, out var hash));
        Assert.Empty(hash);
    }
}
