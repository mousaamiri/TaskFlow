using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TaskFlow.Application.Rbac;
using TaskFlow.Domain.Rbac;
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
