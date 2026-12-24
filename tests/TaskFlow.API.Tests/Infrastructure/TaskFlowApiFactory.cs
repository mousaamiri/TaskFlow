using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using TaskFlow.Application.Rbac;
using TaskFlow.Domain.Rbac;
using TaskFlow.Infrastructure.Persistence;
using TaskFlow.Infrastructure.Security;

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
        // The fixture migrates once in InitializeAsync; disable the host's duplicate startup migration so the
        // background cleanup cannot query while the schema is being applied.
        builder.UseSetting("Database:MigrateOnStartup", "false");
        JwtTestConfiguration.Apply(builder);
        builder.ConfigureServices((context, services) =>
        {
            var connectionString = context.Configuration.GetConnectionString("TaskFlowTests")
                                   ?? throw new InvalidOperationException(
                                       "Connection string 'TaskFlowTests' is not configured. Set it in API user secrets or ConnectionStrings__TaskFlowTests.");

            TestDatabaseGuard.Validate(connectionString, context.Configuration.GetConnectionString("TaskFlow"));
            services.RemoveAll(typeof(DbContextOptions<TaskFlowDbContext>));
            services.RemoveAll(typeof(IDbContextOptionsConfiguration<TaskFlowDbContext>));
            services.AddDbContext<TaskFlowDbContext>(options => options.UseSqlServer(connectionString));

            // This fixture is a single long-lived host shared by the entire SQL-backed suite. Every security
            // test that drives the real login / challenge / enrollment / recovery endpoints therefore shares one
            // HTTP partition, and the production fixed-window limiter ("auth", 30 requests per minute) would be
            // exhausted by the suite's own request burst rather than by a client under test. Neutralise only the
            // "auth" partition for this SQL test host: the production limiter in Program is unchanged and its real
            // 429 behaviour is still asserted by RateLimitApiTests against its own database-less host.
            services.RemoveAll<IConfigureOptions<RateLimiterOptions>>();
            services.Configure<RateLimiterOptions>(options =>
            {
                options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
                options.AddPolicy("auth", _ => RateLimitPartition.GetNoLimiter("taskflow-sql-tests"));
            });

            // The shared SQL host runs the real SessionCleanupHostedService. Left enabled, its immediate run on
            // host start can delete the expired families that individual cleanup tests seed, making their own
            // assertions flaky. The dedicated hosted-service test re-enables it through WithWebHostBuilder.
            services.Configure<SessionCleanupOptions>(options => options.Enabled = false);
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
            if (await HasStaleMigrationHistoryAsync(db))
            {
                throw new InvalidOperationException(
                    "TaskFlow_Tests contains migration history that no longer matches the code " +
                    "(for example after a migration was regenerated). Drop and recreate TaskFlow_Tests, then rerun the tests.");
            }

            await db.Database.MigrateAsync();
            TestDatabaseGuard.ValidateDatabase(connection.Database);
            await db.TaskItems.ExecuteDeleteAsync();
            await db.ProjectMembers.ExecuteDeleteAsync();
            await db.Projects.ExecuteDeleteAsync();
            await ResetRbacDefaultsAsync(db);
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    /// <summary>
    /// Restores the default role-to-permission mapping and clears exceptional grants so RBAC tests start from
    /// the seeded baseline. User role assignments are left alone because tests use uniquely identified users.
    /// </summary>
    public async Task ResetRbacDefaultsAsync()
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        await ResetRbacDefaultsAsync(db);
    }

    private static async Task ResetRbacDefaultsAsync(TaskFlowDbContext db)
    {
        await db.UserPermissions.ExecuteDeleteAsync();
        await db.RolePermissions.ExecuteDeleteAsync();
        foreach (var role in RbacCatalog.Roles)
        {
            foreach (var code in RbacCatalog.CeilingFor(role.Name))
            {
                RbacCatalog.TryGetPermission(code, out var permission);
                db.RolePermissions.Add(new RolePermission(role.Id, permission.Id));
            }
        }

        await db.SaveChangesAsync();
    }

    private static async Task<bool> HasStaleMigrationHistoryAsync(TaskFlowDbContext db)
    {
        var expected = db.Database.GetMigrations().ToHashSet(StringComparer.Ordinal);
        var applied = await db.Database.GetAppliedMigrationsAsync();
        return applied.Any(migration => !expected.Contains(migration));
    }

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
    }
}
