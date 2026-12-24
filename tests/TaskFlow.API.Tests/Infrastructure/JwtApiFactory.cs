using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace TaskFlow.API.Tests.Infrastructure;

/// <summary>
/// Hosts the real API pipeline without a database so JWT validation can be exercised in isolation.
/// </summary>
public sealed class JwtApiFactory : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("Database:MigrateOnStartup", "false");
        builder.UseSetting("SessionCleanup:Enabled", "false");
        builder.UseSetting(
            "ConnectionStrings:TaskFlow",
            "Server=localhost;Database=JwtOnly;Integrated Security=True;TrustServerCertificate=True");
        JwtTestConfiguration.Apply(builder);
    }
}
