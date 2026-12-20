using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TaskFlow.Infrastructure.Persistence;

namespace TaskFlow.API.Tests.Infrastructure;

/// <summary>
/// Runs the real API pipeline against a dedicated SQL Server database
/// with the real migrations applied and an empty Projects table.
/// </summary>
public sealed class TaskFlowApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.ConfigureServices((context, services) =>
        {
            var connectionString = context.Configuration.GetConnectionString("TaskFlowTests")
                ?? throw new InvalidOperationException(
                    "Connection string 'TaskFlowTests' is not configured. Set it in API user secrets or ConnectionStrings__TaskFlowTests.");

            TestDatabaseGuard.Validate(connectionString, context.Configuration.GetConnectionString("TaskFlow"));
            services.RemoveAll(typeof(DbContextOptions<TaskFlowDbContext>));
            services.RemoveAll(typeof(IDbContextOptionsConfiguration<TaskFlowDbContext>));
            services.AddDbContext<TaskFlowDbContext>(options => options.UseSqlServer(connectionString));
        });
    }

    public async Task InitializeAsync()
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        await db.Database.OpenConnectionAsync();
        try
        {
            var connection = db.Database.GetDbConnection();
            TestDatabaseGuard.ValidateDatabase(connection.Database);
            await db.Database.MigrateAsync();
            TestDatabaseGuard.ValidateDatabase(connection.Database);
            await db.Projects.ExecuteDeleteAsync();
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
    }
}
