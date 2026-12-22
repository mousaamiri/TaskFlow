using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace TaskFlow.Infrastructure.Persistence;

/// <summary>
/// Transaction-scoped SQL Server application lock (sp_getapplock). The lock is released automatically at
/// commit/rollback. Callers must have started the transaction that will be committed by the unit-of-work
/// behavior.
/// </summary>
internal static class SqlApplicationLocks
{
    internal static async Task AcquireAsync(
        TaskFlowDbContext db,
        string resource,
        CancellationToken cancellationToken)
    {
        var connection = db.Database.GetDbConnection();
        var openedHere = connection.State != ConnectionState.Open;
        if (openedHere)
        {
            await connection.OpenAsync(cancellationToken);
        }

        try
        {
            await using var command = connection.CreateCommand();
            command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
            command.CommandText = """
                DECLARE @result int;
                EXEC @result = sp_getapplock @Resource = @resource, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000;
                SELECT @result;
                """;
            var resourceParameter = command.CreateParameter();
            resourceParameter.ParameterName = "@resource";
            resourceParameter.Value = resource;
            command.Parameters.Add(resourceParameter);

            var scalar = await command.ExecuteScalarAsync(cancellationToken);
            var result = scalar is null or DBNull ? -999 : Convert.ToInt32(scalar);
            if (result < 0)
            {
                throw new InvalidOperationException($"Could not acquire the application lock '{resource}'.");
            }
        }
        finally
        {
            if (openedHere)
            {
                await connection.CloseAsync();
            }
        }
    }
}
