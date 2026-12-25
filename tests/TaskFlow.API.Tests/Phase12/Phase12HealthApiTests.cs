using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using TaskFlow.API.Health;
using TaskFlow.API.Tests.Infrastructure;

namespace TaskFlow.API.Tests.Phase12;

/// <summary>
/// Health endpoint contract: liveness proves only that the process is running, readiness additionally probes
/// the database, and neither endpoint leaks connection strings, SQL text, server names or exception details.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class Phase12HealthApiTests(TaskFlowApiFactory factory)
{
    private const string UnreachableConnectionString =
        "Server=127.0.0.1,1;Database=TaskFlow;User Id=sa;Password=Not-A-Real-Secret-123!;TrustServerCertificate=True;Connect Timeout=1";

    private static WebApplicationFactoryClientOptions HttpsClientOptions => new()
    {
        BaseAddress = new Uri("https://localhost"),
    };

    [Fact]
    public async Task Liveness_returns_200_healthy_without_a_database()
    {
        using var host = new DatabaseLessApiFactory();
        using var client = host.CreateClient(HttpsClientOptions);

        using var response = await client.GetAsync(HealthEndpointPaths.Live);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("{\"status\":\"Healthy\"}", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Readiness_returns_200_healthy_when_the_database_is_available()
    {
        using var client = factory.CreateClient(HttpsClientOptions);

        using var response = await client.GetAsync(HealthEndpointPaths.Ready);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("{\"status\":\"Healthy\"}", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Readiness_returns_503_unhealthy_without_leaking_internals_when_the_database_is_unavailable()
    {
        using var host = new DatabaseLessApiFactory();
        using var client = host.CreateClient(HttpsClientOptions);

        using var response = await client.GetAsync(HealthEndpointPaths.Ready);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);

        var body = await response.Content.ReadAsStringAsync();
        Assert.Equal("{\"status\":\"Unhealthy\"}", body);
        Assert.DoesNotContain("Server=", body, StringComparison.Ordinal);
        Assert.DoesNotContain("127.0.0.1", body, StringComparison.Ordinal);
        Assert.DoesNotContain("SELECT", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Not-A-Real-Secret", body, StringComparison.Ordinal);
        Assert.DoesNotContain("password", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Exception", body, StringComparison.Ordinal);
        Assert.DoesNotContain("stackTrace", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Health_registration_exposes_the_database_readiness_check()
    {
        var services = new ServiceCollection();
        services.AddTaskFlowHealthChecks();
        using var provider = services.BuildServiceProvider();

        var options = provider.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value;
        var registration = Assert.Single(options.Registrations);

        Assert.Equal(HealthCheckNames.DatabaseReadiness, registration.Name);
        Assert.Equal(HealthStatus.Unhealthy, registration.FailureStatus);
        Assert.Contains(HealthCheckNames.ReadinessTag, registration.Tags);
    }

    private sealed class DatabaseLessApiFactory : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("Database:MigrateOnStartup", "false");
            JwtTestConfiguration.Apply(builder);
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:TaskFlow"] = UnreachableConnectionString,
                    ["SessionCleanup:Enabled"] = "false",
                }));
        }
    }
}
