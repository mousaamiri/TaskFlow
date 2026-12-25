using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using TaskFlow.API.Tests.Infrastructure;

namespace TaskFlow.API.Tests.Phase12;

/// <summary>
/// Startup configuration gate: a missing or syntactically invalid connection string, or invalid JWT settings,
/// must stop the host before it accepts requests, while a valid-but-unreachable database must not. Every host
/// runs in Production so the API does not attempt a startup migration against the (unreachable) database.
/// </summary>
public sealed class Phase12ConfigurationStartupTests
{
    private const string ValidUnreachableConnectionString =
        "Server=127.0.0.1,1;Database=TaskFlow;User Id=sa;Password=Not-A-Real-Secret-123!;TrustServerCertificate=True";

    [Fact]
    public void Missing_connection_string_fails_startup()
    {
        using var inner = new WebApplicationFactory<Program>();
        using var host = inner.WithWebHostBuilder(builder => Configure(
            builder,
            new Dictionary<string, string?>
            {
                ["ConnectionStrings:TaskFlow"] = "",
            }));

        var exception = Record.Exception(() =>
        {
            using var client = host.CreateClient();
        });

        Assert.NotNull(exception);
        Assert.Contains("ConnectionStrings:TaskFlow", exception!.ToString(), StringComparison.Ordinal);
        Assert.Contains("is not configured", exception.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Invalid_connection_string_fails_startup_without_echoing_the_value()
    {
        const string invalidValue = "not-a-connection-string";
        using var inner = new WebApplicationFactory<Program>();
        using var host = inner.WithWebHostBuilder(builder => Configure(
            builder,
            new Dictionary<string, string?>
            {
                ["ConnectionStrings:TaskFlow"] = invalidValue,
            }));

        var exception = Record.Exception(() =>
        {
            using var client = host.CreateClient();
        });

        Assert.NotNull(exception);
        Assert.Contains("ConnectionStrings:TaskFlow", exception!.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(invalidValue, exception.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Valid_but_unreachable_connection_string_starts_in_production()
    {
        using var inner = new WebApplicationFactory<Program>();
        using var host = inner.WithWebHostBuilder(builder => Configure(
            builder,
            new Dictionary<string, string?>
            {
                ["ConnectionStrings:TaskFlow"] = ValidUnreachableConnectionString,
            }));

        using var client = host.CreateClient();

        Assert.NotNull(client);
    }

    [Theory]
    [InlineData("Database=TaskFlow;Integrated Security=True")]
    [InlineData("Server=.;Integrated Security=True")]
    [InlineData("Server=.;Database=TaskFlow;AttachDbFilename=C:\\temp\\taskflow.mdf;Integrated Security=True")]
    public void Incomplete_or_attached_connection_string_fails_startup_without_echoing_the_value(string invalidValue)
    {
        using var inner = new WebApplicationFactory<Program>();
        using var host = inner.WithWebHostBuilder(builder => Configure(
            builder,
            new Dictionary<string, string?>
            {
                ["ConnectionStrings:TaskFlow"] = invalidValue,
            }));

        var exception = Record.Exception(() =>
        {
            using var client = host.CreateClient();
        });

        Assert.NotNull(exception);
        Assert.Contains("ConnectionStrings:TaskFlow", exception!.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(invalidValue, exception.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Missing_jwt_signing_keys_fail_startup()
    {
        using var inner = new WebApplicationFactory<Program>();
        using var host = inner.WithWebHostBuilder(builder => Configure(
            builder,
            new Dictionary<string, string?>
            {
                ["ConnectionStrings:TaskFlow"] = ValidUnreachableConnectionString,
                ["Jwt:SigningKeys:0:Kid"] = "",
                ["Jwt:SigningKeys:0:Algorithm"] = "RS256",
                ["Jwt:SigningKeys:0:PublicKeyPem"] = "",
                ["Jwt:SigningKeys:0:PrivateKeyPem"] = "",
                ["Jwt:SigningKeys:0:IsActive"] = "true",
            },
            applyJwt: false));

        var exception = Record.Exception(() =>
        {
            using var client = host.CreateClient();
        });

        Assert.NotNull(exception);
        Assert.Contains(
            "Jwt:SigningKeys entries must define a non-empty Kid.",
            exception!.ToString(),
            StringComparison.Ordinal);
    }

    [Fact]
    public void Jwt_include_error_details_fails_startup()
    {
        using var inner = new WebApplicationFactory<Program>();
        using var host = inner.WithWebHostBuilder(builder => Configure(
            builder,
            new Dictionary<string, string?>
            {
                ["ConnectionStrings:TaskFlow"] = ValidUnreachableConnectionString,
                ["Jwt:IncludeErrorDetails"] = "true",
            }));

        var exception = Record.Exception(() =>
        {
            using var client = host.CreateClient();
        });

        Assert.NotNull(exception);
        Assert.Contains(
            "Jwt:IncludeErrorDetails must be false",
            exception!.ToString(),
            StringComparison.Ordinal);
    }

    [Fact]
    public void Healthy_configuration_starts()
    {
        using var inner = new WebApplicationFactory<Program>();
        using var host = inner.WithWebHostBuilder(builder => Configure(
            builder,
            new Dictionary<string, string?>
            {
                ["ConnectionStrings:TaskFlow"] = ValidUnreachableConnectionString,
            }));

        using var client = host.CreateClient();

        Assert.NotNull(client);
    }

    private static void Configure(
        IWebHostBuilder builder,
        Dictionary<string, string?> overrides,
        bool applyJwt = true)
    {
        builder.UseEnvironment("Production");
        builder.UseSetting("Database:MigrateOnStartup", "false");
        if (applyJwt)
        {
            JwtTestConfiguration.Apply(builder);
        }

        // In-memory overrides are added last so they win over any ConnectionStrings__TaskFlow environment
        // variable or user secret present in the test process.
        overrides["SessionCleanup:Enabled"] = "false";
        builder.ConfigureAppConfiguration((_, configuration) =>
            configuration.AddInMemoryCollection(overrides));
    }
}
