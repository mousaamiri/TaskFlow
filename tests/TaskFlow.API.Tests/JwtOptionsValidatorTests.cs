using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using TaskFlow.API.Tests.Infrastructure;
using TaskFlow.Infrastructure.Security;

namespace TaskFlow.API.Tests;

public sealed class JwtOptionsValidatorTests
{
    private static ValidateOptionsResult Validate(JwtOptions options) =>
        new JwtOptionsValidator().Validate(null, options);

    private static void AssertFails(JwtOptions options, string expectedMessage)
    {
        var result = Validate(options);
        Assert.True(result.Failed);
        Assert.Contains(expectedMessage, result.FailureMessage, StringComparison.Ordinal);
    }

    private static JwtOptions Build(
        string issuer = JwtTestConfiguration.Issuer,
        string audience = JwtTestConfiguration.Audience,
        int lifetime = JwtTestConfiguration.LifetimeSeconds,
        int skew = JwtTestConfiguration.ClockSkewSeconds,
        string activeKeyId = JwtTestConfiguration.Kid,
        List<JwtSigningKey>? signingKeys = null,
        bool mapInboundClaims = false,
        bool includeErrorDetails = false) => new()
        {
            Issuer = issuer,
            Audience = audience,
            AccessTokenLifetimeSeconds = lifetime,
            ClockSkewSeconds = skew,
            ActiveKeyId = activeKeyId,
            MapInboundClaims = mapInboundClaims,
            NameClaimType = "name",
            RoleClaimType = "role",
            IncludeErrorDetails = includeErrorDetails,
            SigningKeys = signingKeys ?? [JwtTestConfiguration.CreateSigningKeyOptions()],
        };

    [Fact]
    public void Accepts_valid_options()
    {
        Assert.True(Validate(JwtTestConfiguration.CreateValidOptions()).Succeeded);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void Rejects_missing_issuer(string issuer)
    {
        AssertFails(Build(issuer: issuer), "Jwt:Issuer must be configured.");
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void Rejects_missing_audience(string audience)
    {
        AssertFails(Build(audience: audience), "Jwt:Audience must be configured.");
    }

    [Fact]
    public void Rejects_empty_signing_keys()
    {
        AssertFails(Build(signingKeys: []), "Jwt:SigningKeys must contain at least one key.");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(601)]
    public void Rejects_lifetime_outside_the_allowed_range(int lifetime)
    {
        AssertFails(
            Build(lifetime: lifetime),
            "Jwt:AccessTokenLifetimeSeconds must be between 1 and 600 seconds.");
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(61)]
    public void Rejects_clock_skew_outside_the_allowed_range(int skew)
    {
        AssertFails(Build(skew: skew), "Jwt:ClockSkewSeconds must be between 0 and 60 seconds.");
    }

    [Fact]
    public void Rejects_options_without_an_active_key()
    {
        var options = Build(signingKeys: [JwtTestConfiguration.CreateSigningKeyOptions(isActive: false)]);

        AssertFails(options, "Jwt:SigningKeys must define exactly one active signing key.");
    }

    [Fact]
    public void Rejects_options_with_multiple_active_keys()
    {
        var options = Build(
            activeKeyId: "key-1",
            signingKeys:
            [
                JwtTestConfiguration.CreateSigningKeyOptions(kid: "key-1"),
                JwtTestConfiguration.CreateSigningKeyOptions(kid: "key-2"),
            ]);

        AssertFails(options, "Jwt:SigningKeys must define exactly one active signing key.");
    }

    [Fact]
    public void Rejects_active_key_id_that_does_not_match_a_signing_key()
    {
        AssertFails(
            Build(activeKeyId: "missing-key"),
            "Jwt:ActiveKeyId must match the active signing key's Kid.");
    }

    [Fact]
    public void Rejects_duplicate_key_ids()
    {
        var options = Build(
            activeKeyId: "duplicate",
            signingKeys:
            [
                JwtTestConfiguration.CreateSigningKeyOptions(kid: "duplicate"),
                JwtTestConfiguration.CreateSigningKeyOptions(kid: "duplicate", isActive: false),
            ]);

        AssertFails(options, "Jwt:SigningKeys contains a duplicate Kid 'duplicate'.");
    }

    [Fact]
    public void Rejects_empty_key_id()
    {
        var options = Build(
            activeKeyId: "",
            signingKeys: [JwtTestConfiguration.CreateSigningKeyOptions(kid: "")]);

        AssertFails(options, "Jwt:SigningKeys entries must define a non-empty Kid.");
    }

    [Fact]
    public void Rejects_non_rs256_algorithm()
    {
        var options = Build(
            signingKeys: [JwtTestConfiguration.CreateSigningKeyOptions(algorithm: "HS256")]);

        AssertFails(options, "must use algorithm 'RS256'.");
    }

    [Fact]
    public void Rejects_invalid_pem_material()
    {
        var options = Build(
            signingKeys:
            [
                JwtTestConfiguration.CreateSigningKeyOptions(
                    privateKeyPem: "not-a-pem",
                    publicKeyPem: "not-a-pem"),
            ]);

        var result = Validate(options);
        Assert.True(result.Failed);
        Assert.Contains("has an invalid public key.", result.FailureMessage, StringComparison.Ordinal);
        Assert.Contains("has an invalid private key.", result.FailureMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void Rejects_invalid_public_pem()
    {
        var options = Build(
            signingKeys: [JwtTestConfiguration.CreateSigningKeyOptions(publicKeyPem: "not-a-pem")]);

        AssertFails(options, "has an invalid public key.");
    }

    [Fact]
    public void Rejects_invalid_private_pem()
    {
        var options = Build(
            signingKeys: [JwtTestConfiguration.CreateSigningKeyOptions(privateKeyPem: "not-a-pem")]);

        AssertFails(options, "has an invalid private key.");
    }

    [Fact]
    public void Rejects_mismatched_active_key_pair()
    {
        using var privateKey = RSA.Create(2048);
        using var publicKey = RSA.Create(2048);
        var options = Build(
            signingKeys:
            [
                JwtTestConfiguration.CreateSigningKeyOptions(
                    privateKeyPem: privateKey.ExportPkcs8PrivateKeyPem(),
                    publicKeyPem: publicKey.ExportSubjectPublicKeyInfoPem()),
            ]);

        AssertFails(options, "public key does not match the private key.");
    }

    [Fact]
    public void Rejects_private_material_in_public_pem()
    {
        var options = Build(
            signingKeys:
            [
                JwtTestConfiguration.CreateSigningKeyOptions(
                    publicKeyPem: JwtTestConfiguration.PrivateKeyPem),
            ]);

        AssertFails(options, "public key must not contain private key material.");
    }

    [Fact]
    public void Rejects_map_inbound_claims_enabled()
    {
        AssertFails(
            Build(mapInboundClaims: true),
            "Jwt:MapInboundClaims must be false for the current claim policy.");
    }

    [Fact]
    public void Rejects_unexpected_name_claim_type()
    {
        var options = Build();
        options.NameClaimType = "sub";

        AssertFails(options, "Jwt:NameClaimType must be 'name' for the current claim policy.");
    }

    [Fact]
    public void Rejects_unexpected_role_claim_type()
    {
        var options = Build();
        options.RoleClaimType = "http://schemas.microsoft.com/ws/2008/06/identity/claims/role";

        AssertFails(options, "Jwt:RoleClaimType must be 'role' for the current claim policy.");
    }

    [Fact]
    public void Rejects_include_error_details_enabled()
    {
        AssertFails(
            Build(includeErrorDetails: true),
            "Jwt:IncludeErrorDetails must be false to avoid exposing validation details.");
    }

    [Fact]
    public void Accepts_pem_with_literal_newline_escapes()
    {
        var escapedPrivate = EscapeNewlines(JwtTestConfiguration.PrivateKeyPem);
        var escapedPublic = EscapeNewlines(JwtTestConfiguration.PublicKeyPem);
        var options = Build(
            signingKeys:
            [
                JwtTestConfiguration.CreateSigningKeyOptions(
                    privateKeyPem: escapedPrivate,
                    publicKeyPem: escapedPublic),
            ]);

        Assert.True(Validate(options).Succeeded);
    }

    [Fact]
    public void Rejects_rsa_keys_smaller_than_2048_bits()
    {
        using var weak = RSA.Create(1024);
        var options = Build(
            signingKeys:
            [
                JwtTestConfiguration.CreateSigningKeyOptions(
                    privateKeyPem: weak.ExportPkcs8PrivateKeyPem(),
                    publicKeyPem: weak.ExportSubjectPublicKeyInfoPem()),
            ]);

        AssertFails(options, "must be at least 2048 bits.");
    }

    [Fact]
    public void Rejects_active_key_without_private_key()
    {
        var options = Build(
            signingKeys: [JwtTestConfiguration.CreateSigningKeyOptions(privateKeyPem: "")]);

        AssertFails(options, "has an invalid private key.");
    }

    [Fact]
    public void Startup_fails_when_jwt_options_are_invalid()
    {
        using var inner = new WebApplicationFactory<Program>();
        using var factory = inner.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("Database:MigrateOnStartup", "false");
            builder.UseSetting("SessionCleanup:Enabled", "false");
            builder.UseSetting(
                "ConnectionStrings:TaskFlow",
                "Server=localhost;Database=JwtOnly;Integrated Security=True;TrustServerCertificate=True");
            JwtTestConfiguration.Apply(builder);
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Jwt:MapInboundClaims"] = "true",
                }));
        });

        var exception = Record.Exception(() =>
        {
            using var client = factory.CreateClient();
        });

        Assert.NotNull(exception);
        Assert.Contains(
            "Jwt:MapInboundClaims must be false",
            exception!.ToString(),
            StringComparison.Ordinal);
    }

    private static string EscapeNewlines(string pem) =>
        pem.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal);
}
