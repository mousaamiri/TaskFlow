using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow.API.Tests.Infrastructure;
using TaskFlow.Domain.Projects;
using TaskFlow.Domain.Tasks;
using TaskFlow.Infrastructure.Identity;
using TaskFlow.Infrastructure.Persistence;

namespace TaskFlow.API.Tests.Phase12;

/// <summary>
/// Phase 12 does not change the schema, so these tests prove the latest migration set still installs cleanly
/// on an empty database, is idempotent on re-run, and preserves existing data. Every database is uniquely
/// named with the <c>TaskFlow_Tests_P12</c> prefix and dropped in a <c>finally</c> block.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class Phase12MigrationTests(TaskFlowApiFactory factory)
{
    private const string DatabasePrefix = "TaskFlow_Tests_P12";
    private const string LatestMigration = "20261223150827_AddPhase10ReplayRing";

    private static readonly string[] ExpectedTables =
    [
        "AspNetUsers",
        "AspNetRoles",
        "AspNetUserRoles",
        "UserProfiles",
        "Projects",
        "ProjectMembers",
        "TaskItems",
        "Permissions",
        "RolePermissions",
        "UserPermissions",
        "RefreshSessions",
        "RefreshTokens",
        "AuditLogs",
        "TwoFactorChallenges",
    ];

    [Fact]
    public async Task Fresh_database_migrates_to_latest_with_no_pending_migrations_and_expected_tables()
    {
        var builder = new SqlConnectionStringBuilder(GetBaseConnection());
        var database = $"{DatabasePrefix}Fresh_{Guid.NewGuid():N}";

        try
        {
            await CreateDatabaseAsync(builder, database);
            await using var db = CreateContext(builder, database);

            await db.Database.MigrateAsync();

            var applied = (await db.Database.GetAppliedMigrationsAsync()).ToList();
            Assert.Contains(LatestMigration, applied);
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());

            foreach (var table in ExpectedTables)
            {
                Assert.True(await TableExistsAsync(db, table), $"Expected table '{table}' to exist.");
            }
        }
        finally
        {
            await DropDatabaseAsync(builder, database);
        }
    }

    [Fact]
    public async Task Migrate_on_an_already_migrated_database_is_a_noop()
    {
        var builder = new SqlConnectionStringBuilder(GetBaseConnection());
        var database = $"{DatabasePrefix}Idempotent_{Guid.NewGuid():N}";
        var projectId = Guid.NewGuid();
        var projectName = $"Phase 12 idempotent {Guid.NewGuid():N}";

        try
        {
            await CreateDatabaseAsync(builder, database);

            await using (var db = CreateContext(builder, database))
            {
                await db.Database.MigrateAsync();
                db.Projects.Add(Project.Create(
                    projectId,
                    projectName,
                    "Created before the second migration run.",
                    DateTimeOffset.UtcNow));
                await db.SaveChangesAsync();
            }

            List<string> appliedBefore;
            await using (var db = CreateContext(builder, database))
            {
                appliedBefore = (await db.Database.GetAppliedMigrationsAsync())
                    .OrderBy(migration => migration, StringComparer.Ordinal)
                    .ToList();

                await db.Database.MigrateAsync();

                var appliedAfter = (await db.Database.GetAppliedMigrationsAsync())
                    .OrderBy(migration => migration, StringComparer.Ordinal)
                    .ToList();
                Assert.Equal(appliedBefore, appliedAfter);
                Assert.Empty(await db.Database.GetPendingMigrationsAsync());
            }

            await using (var db = CreateContext(builder, database))
            {
                var project = await db.Projects.AsNoTracking().SingleAsync(item => item.Id == projectId);
                Assert.Equal(projectName, project.Name.Value);
                Assert.Equal(1, await db.Projects.CountAsync());
            }
        }
        finally
        {
            await DropDatabaseAsync(builder, database);
        }
    }

    [Fact]
    public async Task Re_running_migrations_preserves_seeded_data_and_migration_history()
    {
        var builder = new SqlConnectionStringBuilder(GetBaseConnection());
        var database = $"{DatabasePrefix}Upgrade_{Guid.NewGuid():N}";
        var now = DateTimeOffset.UtcNow;
        var userId = Guid.NewGuid();
        var email = $"p12-upgrade-{userId:N}@example.com";
        var projectId = Guid.NewGuid();
        var projectName = $"Phase 12 upgrade {Guid.NewGuid():N}";
        var taskId = Guid.NewGuid();

        try
        {
            await CreateDatabaseAsync(builder, database);

            await using (var db = CreateContext(builder, database))
            {
                // The latest migration equals the v0.11 schema; Phase 12 itself does not change the schema.
                await db.Database.MigrateAsync();

                db.Users.Add(new ApplicationUser
                {
                    Id = userId,
                    UserName = email,
                    NormalizedUserName = email.ToUpperInvariant(),
                    Email = email,
                    NormalizedEmail = email.ToUpperInvariant(),
                    EmailConfirmed = true,
                    IsActive = true,
                    AccessVersion = ApplicationUser.InitialAccessVersion,
                    CreatedAtUtc = now,
                    SecurityStamp = Guid.NewGuid().ToString(),
                    ConcurrencyStamp = Guid.NewGuid().ToString(),
                    LockoutEnabled = true,
                });
                db.Projects.Add(Project.Create(projectId, projectName, "Phase 12 upgrade sample project.", now));
                db.ProjectMembers.Add(ProjectMember.Create(projectId, userId, ProjectResponsibility.Employee, now));
                db.TaskItems.Add(TaskItem.Create(
                    taskId,
                    projectId,
                    "Phase 12 sample task",
                    "Non-sensitive sample task.",
                    userId,
                    null,
                    null,
                    now));
                await db.SaveChangesAsync();
            }

            List<string> appliedBefore;
            await using (var db = CreateContext(builder, database))
            {
                appliedBefore = (await db.Database.GetAppliedMigrationsAsync())
                    .OrderBy(migration => migration, StringComparer.Ordinal)
                    .ToList();

                await db.Database.MigrateAsync();

                var appliedAfter = (await db.Database.GetAppliedMigrationsAsync())
                    .OrderBy(migration => migration, StringComparer.Ordinal)
                    .ToList();
                Assert.Equal(appliedBefore, appliedAfter);
                Assert.Contains(LatestMigration, appliedAfter);
                Assert.Empty(await db.Database.GetPendingMigrationsAsync());
            }

            await using (var db = CreateContext(builder, database))
            {
                var user = await db.Users.AsNoTracking().SingleAsync(item => item.Id == userId);
                Assert.Equal(email, user.Email);
                Assert.Equal(email.ToUpperInvariant(), user.NormalizedEmail);
                Assert.True(user.EmailConfirmed);
                Assert.True(user.IsActive);
                Assert.Equal(ApplicationUser.InitialAccessVersion, user.AccessVersion);

                var project = await db.Projects.AsNoTracking().SingleAsync(item => item.Id == projectId);
                Assert.Equal(projectName, project.Name.Value);
                Assert.Equal("Phase 12 upgrade sample project.", project.Description);

                var member = await db.ProjectMembers.AsNoTracking()
                    .SingleAsync(item => item.ProjectId == projectId && item.UserId == userId);
                Assert.Equal(ProjectResponsibility.Employee, member.Responsibility);
                Assert.True(member.IsActive);

                var task = await db.TaskItems.AsNoTracking().SingleAsync(item => item.Id == taskId);
                Assert.Equal(projectId, task.ProjectId);
                Assert.Equal("Phase 12 sample task", task.Title);
                Assert.Equal("Non-sensitive sample task.", task.Description);
                Assert.Equal(userId, task.CreatedBy);
                Assert.Equal(TaskItemStatus.Todo, task.Status);
            }
        }
        finally
        {
            await DropDatabaseAsync(builder, database);
        }
    }

    private string GetBaseConnection() =>
        factory.Services.GetRequiredService<IConfiguration>().GetConnectionString("TaskFlowTests")
        ?? throw new InvalidOperationException("Connection string 'TaskFlowTests' is not configured.");

    private static async Task<bool> TableExistsAsync(TaskFlowDbContext db, string tableName)
    {
        await db.Database.OpenConnectionAsync();
        var connection = db.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT CASE WHEN OBJECT_ID(@tableName, 'U') IS NOT NULL THEN 1 ELSE 0 END";
        var parameter = command.CreateParameter();
        parameter.ParameterName = "@tableName";
        parameter.Value = tableName;
        command.Parameters.Add(parameter);
        var value = await command.ExecuteScalarAsync();
        return Convert.ToInt32(value) == 1;
    }

    private static TaskFlowDbContext CreateContext(SqlConnectionStringBuilder template, string database)
    {
        var builder = new SqlConnectionStringBuilder(template.ConnectionString) { InitialCatalog = database };
        var options = new DbContextOptionsBuilder<TaskFlowDbContext>()
            .UseSqlServer(builder.ConnectionString)
            .Options;
        return new TaskFlowDbContext(options);
    }

    private static async Task CreateDatabaseAsync(SqlConnectionStringBuilder template, string database)
    {
        EnsureOwnedDatabaseName(database);
        var master = new SqlConnectionStringBuilder(template.ConnectionString) { InitialCatalog = "master" };
        await using var connection = new SqlConnection(master.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"CREATE DATABASE [{database}];";
        await command.ExecuteNonQueryAsync();
    }

    private static async Task DropDatabaseAsync(SqlConnectionStringBuilder template, string database)
    {
        EnsureOwnedDatabaseName(database);
        var master = new SqlConnectionStringBuilder(template.ConnectionString) { InitialCatalog = "master" };
        await using var connection = new SqlConnection(master.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText =
            $"IF DB_ID('{database}') IS NOT NULL BEGIN " +
            $"ALTER DATABASE [{database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; " +
            $"DROP DATABASE [{database}]; END;";
        await command.ExecuteNonQueryAsync();
    }

    private static void EnsureOwnedDatabaseName(string database)
    {
        if (!database.StartsWith(DatabasePrefix, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "Phase 12 migration tests may only create and drop databases prefixed with 'TaskFlow_Tests_P12'.");
        }
    }
}
