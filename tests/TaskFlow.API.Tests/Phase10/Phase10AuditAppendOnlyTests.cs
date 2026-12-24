using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow.API.Tests.Infrastructure;
using TaskFlow.Application.Audit;
using TaskFlow.Domain.Audit;
using TaskFlow.Infrastructure.Persistence;

namespace TaskFlow.API.Tests.Phase10;

/// <summary>
/// Append-only proof for security audit: the application interceptor rejects a change-tracked mutation and
/// the database trigger rejects a raw UPDATE/DELETE, while inserts remain allowed.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class Phase10AuditAppendOnlyTests(TaskFlowApiFactory factory)
{
    [Fact]
    public async Task Application_interceptor_rejects_an_audit_mutation()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        var log = AuditLog.Create(
            null,
            "test.appendonly.interceptor",
            AuditResourceTypes.User,
            Guid.NewGuid().ToString(),
            AuditOutcomes.Success,
            DateTimeOffset.UtcNow,
            "test-trace");
        db.AuditLogs.Add(log);
        await db.SaveChangesAsync();

        db.Entry(log).State = EntityState.Modified;
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        Assert.Contains("append-only", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Database_trigger_blocks_a_raw_update_and_delete()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        Assert.Equal(
            1,
            await ScalarAsync(db, "SELECT CASE WHEN OBJECT_ID('TR_AuditLogs_AppendOnly','TR') IS NOT NULL THEN 1 ELSE 0 END"));
        var log = AuditLog.Create(
            null,
            "test.appendonly.trigger",
            AuditResourceTypes.User,
            Guid.NewGuid().ToString(),
            AuditOutcomes.Success,
            DateTimeOffset.UtcNow,
            "test-trace");
        db.AuditLogs.Add(log);
        await db.SaveChangesAsync();
        var id = log.Id;

        var update = await Assert.ThrowsAnyAsync<Exception>(async () =>
            await db.AuditLogs.Where(row => row.Id == id)
                .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.Action, "tampered")));
        AssertAppendOnlyTrigger(update);

        var delete = await Assert.ThrowsAnyAsync<Exception>(async () =>
            await db.AuditLogs.Where(row => row.Id == id).ExecuteDeleteAsync());
        AssertAppendOnlyTrigger(delete);

        var persisted = await db.AuditLogs.AsNoTracking().SingleAsync(row => row.Id == id);
        Assert.Equal("test.appendonly.trigger", persisted.Action);
    }

    /// <summary>
    /// The trigger error can surface inside an EF Core / logging wrapper, so walk the inner-exception chain for
    /// the SQL Server error rather than inspecting only the outermost message.
    /// </summary>
    private static void AssertAppendOnlyTrigger(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is SqlException sql)
            {
                Assert.Equal(51000, sql.Number);
                Assert.Contains("AuditLogs is append-only.", sql.Message, StringComparison.Ordinal);
                return;
            }
        }

        Assert.Fail($"Expected SqlException 51000 from the append-only trigger, got {exception.GetType().Name}: {exception.Message}");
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

    [Fact]
    public async Task Application_interceptor_rejects_an_audit_delete_and_keeps_the_row()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        var log = AuditLog.Create(
            null,
            "test.appendonly.delete",
            AuditResourceTypes.User,
            Guid.NewGuid().ToString(),
            AuditOutcomes.Success,
            DateTimeOffset.UtcNow,
            "test-trace");
        db.AuditLogs.Add(log);
        await db.SaveChangesAsync();
        var id = log.Id;

        db.Entry(log).State = EntityState.Deleted;
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        Assert.Contains("append-only", exception.Message, StringComparison.OrdinalIgnoreCase);

        using var verifyScope = factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        Assert.True(await verifyDb.AuditLogs.AsNoTracking().AnyAsync(row => row.Id == id));
    }

    [Fact]
    public async Task Application_interceptor_accepts_a_newly_added_audit_row()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        var log = AuditLog.Create(
            null,
            "test.appendonly.insert",
            AuditResourceTypes.User,
            Guid.NewGuid().ToString(),
            AuditOutcomes.Success,
            DateTimeOffset.UtcNow,
            "test-trace");
        db.AuditLogs.Add(log);
        await db.SaveChangesAsync();

        Assert.True(log.Id > 0);
        using var verifyScope = factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        var persisted = await verifyDb.AuditLogs.AsNoTracking().SingleAsync(row => row.Id == log.Id);
        Assert.Equal("test.appendonly.insert", persisted.Action);
    }
}
