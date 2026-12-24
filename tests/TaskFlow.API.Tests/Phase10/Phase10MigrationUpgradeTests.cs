using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow.API.Tests.Infrastructure;
using TaskFlow.Domain.Projects;
using TaskFlow.Infrastructure.Persistence;

namespace TaskFlow.API.Tests.Phase10;

/// <summary>
/// Migration acceptance tests for the Phase 10 identity-hardening migration. A live v0.9 database is upgraded
/// in place and must keep every existing identity, session and project row while the new audit and challenge
/// schema is added, and a clean install must still succeed.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class Phase10MigrationUpgradeTests(TaskFlowApiFactory factory)
{
    private const string PrePhase10Migration = "20261223053737_AddRefreshTokens";
    private const string Phase10Migration = "20261223115911_AddPhase10IdentityHardening";
    private const string ReplayRingMigration = "20261223150827_AddPhase10ReplayRing";

    [Fact]
    public async Task Migrations_upgrade_from_v090_preserves_data_and_adds_the_phase10_schema()
    {
        var baseConnection = factory.Services.GetRequiredService<IConfiguration>().GetConnectionString("TaskFlowTests")!;
        var builder = new SqlConnectionStringBuilder(baseConnection);
        var upgradeDb = $"TaskFlow_Tests_P10Upgrade_{Guid.NewGuid():N}";
        var cleanDb = $"TaskFlow_Tests_P10Clean_{Guid.NewGuid():N}";

        try
        {
            await CreateDatabaseAsync(builder, upgradeDb);
            await CreateDatabaseAsync(builder, cleanDb);

            Guid userId;
            Guid roleId;
            Guid projectId;
            Guid sessionId;
            Guid tokenId;
            List<(Guid Id, string Code)> permissionsBefore = [];
            List<(Guid RoleId, Guid PermissionId)> rolePermissionsBefore = [];
            await using (var db = CreateContext(builder, upgradeDb))
            {
                var migrator = db.Database.GetService<IMigrator>();
                await migrator.MigrateAsync(PrePhase10Migration);

                permissionsBefore = (await db.Permissions.AsNoTracking()
                    .OrderBy(permission => permission.Id)
                    .Select(permission => new { permission.Id, permission.Code })
                    .ToListAsync())
                    .Select(permission => (permission.Id, permission.Code))
                    .ToList();
                rolePermissionsBefore = (await db.RolePermissions.AsNoTracking()
                    .OrderBy(row => row.RoleId).ThenBy(row => row.PermissionId)
                    .Select(row => new { row.RoleId, row.PermissionId })
                    .ToListAsync())
                    .Select(row => (row.RoleId, row.PermissionId))
                    .ToList();

                userId = Guid.NewGuid();
                roleId = (await db.Roles.SingleAsync(role => role.NormalizedName == "VIEWER")).Id;
                var now = DateTimeOffset.UtcNow;
                // The user row is seeded with raw SQL against the v0.9 schema: the current EF model also maps
                // Phase 10 columns that do not exist yet at this migration level.
                var email = $"p10-upgrade-{userId:N}@example.com";
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO [AspNetUsers]
                        ([Id], [IsActive], [CreatedAtUtc], [UserName], [NormalizedUserName], [Email], [NormalizedEmail],
                         [EmailConfirmed], [SecurityStamp], [ConcurrencyStamp], [PhoneNumberConfirmed], [TwoFactorEnabled],
                         [LockoutEnabled], [AccessFailedCount], [AccessVersion])
                    VALUES
                        ({userId}, {true}, {now}, {email}, {email.ToUpperInvariant()}, {email}, {email.ToUpperInvariant()},
                         {true}, {Guid.NewGuid().ToString()}, {Guid.NewGuid().ToString()}, {false}, {false},
                         {true}, {0}, {7L})
                    """);
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO [AspNetUserRoles] ([UserId], [RoleId]) VALUES ({userId}, {roleId})
                    """);

                // A v0.9 session family (session + one live token) that must survive the upgrade unchanged and
                // pick up the new columns with their safe defaults.
                sessionId = Guid.NewGuid();
                tokenId = Guid.NewGuid();
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO [RefreshSessions]
                        ([Id], [UserId], [AccessVersionAtLogin], [CreatedAtUtc], [ExpiresAtUtc],
                         [LastRotatedAtUtc], [RevokedAtUtc], [RevocationReason], [ConcurrencyStamp])
                    VALUES
                        ({sessionId}, {userId}, {7L}, {now}, {now.AddDays(14)},
                         {null}, {null}, {null}, {Guid.NewGuid()})
                    """);
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO [RefreshTokens]
                        ([Id], [SessionId], [UserId], [TokenHash], [CreatedAtUtc], [ExpiresAtUtc],
                         [ConsumedAtUtc], [RevokedAtUtc], [ReplacedById], [ConcurrencyStamp])
                    VALUES
                        ({tokenId}, {sessionId}, {userId}, {new byte[32]}, {now}, {now.AddDays(14)},
                         {null}, {null}, {null}, {Guid.NewGuid()})
                    """);

                var project = Project.Create(Guid.NewGuid(), "Phase 10 upgrade project", null, now);
                projectId = project.Id;
                db.Projects.Add(project);
                db.ProjectMembers.Add(ProjectMember.Create(
                    projectId, userId, ProjectResponsibility.Employee, now));
                await db.SaveChangesAsync();

                await migrator.MigrateAsync();
            }

            await using (var db = CreateContext(builder, upgradeDb))
            {
                var applied = await db.Database.GetAppliedMigrationsAsync();
                Assert.Contains(Phase10Migration, applied);
                Assert.Contains(ReplayRingMigration, applied);

                var user = await db.Users.AsNoTracking().SingleAsync(item => item.Id == userId);
                Assert.Equal(7, user.AccessVersion);
                Assert.True(user.IsActive);
                Assert.False(user.TwoFactorEnabled);
                Assert.Null(user.PendingAuthenticatorKey);
                Assert.Null(user.PendingAuthenticatorKeyCreatedAtUtc);
                Assert.Null(user.LastAcceptedTwoFactorCodeHash);
                Assert.Null(user.LastAcceptedTwoFactorCodeAtUtc);
                Assert.Null(user.LastAcceptedTwoFactorCodeHashes);
                Assert.Null(user.TwoFactorRecoveryAuthorizationHash);
                Assert.Null(user.TwoFactorRecoveryAuthorizationExpiresAtUtc);

                Assert.True(await db.Roles.AsNoTracking().AnyAsync(role => role.Id == roleId));
                Assert.True(await db.UserRoles.AsNoTracking().AnyAsync(row => row.UserId == userId && row.RoleId == roleId));
                Assert.True(await db.Projects.AsNoTracking().AnyAsync(project => project.Id == projectId));
                Assert.True(await db.ProjectMembers.AsNoTracking()
                    .AnyAsync(member => member.UserId == userId && member.ProjectId == projectId));

                var permissionsAfter = (await db.Permissions.AsNoTracking()
                    .OrderBy(permission => permission.Id)
                    .Select(permission => new { permission.Id, permission.Code })
                    .ToListAsync())
                    .Select(permission => (permission.Id, permission.Code))
                    .ToList();
                Assert.NotEmpty(permissionsAfter);
                Assert.Equal(permissionsBefore, permissionsAfter);
                var rolePermissionsAfter = (await db.RolePermissions.AsNoTracking()
                    .OrderBy(row => row.RoleId).ThenBy(row => row.PermissionId)
                    .Select(row => new { row.RoleId, row.PermissionId })
                    .ToListAsync())
                    .Select(row => (row.RoleId, row.PermissionId))
                    .ToList();
                Assert.NotEmpty(rolePermissionsAfter);
                Assert.Equal(rolePermissionsBefore, rolePermissionsAfter);

                var session = await db.RefreshSessions.AsNoTracking().SingleAsync(item => item.Id == sessionId);
                Assert.False(session.TwoFactorVerifiedAtLogin);
                Assert.Null(session.RevokedAtUtc);
                Assert.True(await db.RefreshTokens.AsNoTracking().AnyAsync(item => item.Id == tokenId));

                Assert.Equal(0, await db.AuditLogs.AsNoTracking().CountAsync());
                Assert.Equal(0, await db.TwoFactorChallenges.AsNoTracking().CountAsync());
                Assert.Equal(1, await ScalarAsync(db, "SELECT CASE WHEN OBJECT_ID('AuditLogs','U') IS NOT NULL THEN 1 ELSE 0 END AS [Value]"));
                Assert.Equal(1, await ScalarAsync(db, "SELECT CASE WHEN OBJECT_ID('TR_AuditLogs_AppendOnly') IS NOT NULL THEN 1 ELSE 0 END AS [Value]"));
            }

            await using (var db = CreateContext(builder, cleanDb))
            {
                await db.Database.MigrateAsync();

                var applied = await db.Database.GetAppliedMigrationsAsync();
                Assert.Contains(Phase10Migration, applied);
                Assert.Contains(ReplayRingMigration, applied);
                Assert.Equal(0, await db.AuditLogs.AsNoTracking().CountAsync());
                Assert.Equal(0, await db.TwoFactorChallenges.AsNoTracking().CountAsync());
                Assert.True(await db.Roles.AsNoTracking().AnyAsync());
            }
        }
        finally
        {
            await DropDatabaseAsync(builder, upgradeDb);
            await DropDatabaseAsync(builder, cleanDb);
        }
    }

    [Fact]
    public async Task Migrations_roll_back_to_v090_removing_only_the_phase10_schema()
    {
        var baseConnection = factory.Services.GetRequiredService<IConfiguration>().GetConnectionString("TaskFlowTests")!;
        var builder = new SqlConnectionStringBuilder(baseConnection);
        var database = $"TaskFlow_Tests_P10Rollback_{Guid.NewGuid():N}";

        try
        {
            await CreateDatabaseAsync(builder, database);
            await using (var db = CreateContext(builder, database))
            {
                var migrator = db.Database.GetService<IMigrator>();
                await migrator.MigrateAsync();
                Assert.Contains(ReplayRingMigration, await db.Database.GetAppliedMigrationsAsync());

                await migrator.MigrateAsync(PrePhase10Migration);
                var applied = await db.Database.GetAppliedMigrationsAsync();
                Assert.Contains(PrePhase10Migration, applied);
                Assert.DoesNotContain(Phase10Migration, applied);
                Assert.DoesNotContain(ReplayRingMigration, applied);

                Assert.Equal(0, await ScalarAsync(db, "SELECT CASE WHEN OBJECT_ID('AuditLogs','U') IS NOT NULL THEN 1 ELSE 0 END AS [Value]"));
                Assert.Equal(0, await ScalarAsync(db, "SELECT CASE WHEN OBJECT_ID('TwoFactorChallenges','U') IS NOT NULL THEN 1 ELSE 0 END AS [Value]"));
                Assert.Equal(0, await ScalarAsync(db, "SELECT CASE WHEN COL_LENGTH('AspNetUsers','TwoFactorRecoveryAuthorizationExpiresAtUtc') IS NOT NULL THEN 1 ELSE 0 END AS [Value]"));
                Assert.Equal(0, await ScalarAsync(db, "SELECT CASE WHEN COL_LENGTH('AspNetUsers','LastAcceptedTwoFactorCodeHashes') IS NOT NULL THEN 1 ELSE 0 END AS [Value]"));
                Assert.Equal(0, await ScalarAsync(db, "SELECT CASE WHEN COL_LENGTH('RefreshSessions','TwoFactorVerifiedAtLogin') IS NOT NULL THEN 1 ELSE 0 END AS [Value]"));

                Assert.Equal(1, await ScalarAsync(db, "SELECT CASE WHEN COL_LENGTH('AspNetUsers','AccessVersion') IS NOT NULL THEN 1 ELSE 0 END AS [Value]"));
                Assert.Equal(1, await ScalarAsync(db, "SELECT CASE WHEN COL_LENGTH('RefreshSessions','RevokedAtUtc') IS NOT NULL THEN 1 ELSE 0 END AS [Value]"));
                Assert.Equal(1, await ScalarAsync(db, "SELECT CASE WHEN OBJECT_ID('RefreshTokens','U') IS NOT NULL THEN 1 ELSE 0 END AS [Value]"));
                Assert.Equal(1, await ScalarAsync(db, "SELECT CASE WHEN OBJECT_ID('Permissions','U') IS NOT NULL THEN 1 ELSE 0 END AS [Value]"));
                Assert.Equal(1, await ScalarAsync(db, "SELECT CASE WHEN OBJECT_ID('RolePermissions','U') IS NOT NULL THEN 1 ELSE 0 END AS [Value]"));
            }
        }
        finally
        {
            await DropDatabaseAsync(builder, database);
        }
    }

    private static async Task<int> ScalarAsync(TaskFlowDbContext db, string sql)
    {
        await db.Database.OpenConnectionAsync();
        var connection = db.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        var value = await command.ExecuteScalarAsync();
        return Convert.ToInt32(value);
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
        var master = new SqlConnectionStringBuilder(template.ConnectionString) { InitialCatalog = "master" };
        await using var connection = new SqlConnection(master.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"CREATE DATABASE [{database}];";
        await command.ExecuteNonQueryAsync();
    }

    private static async Task DropDatabaseAsync(SqlConnectionStringBuilder template, string database)
    {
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
}
