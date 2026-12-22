using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace TaskFlow.API.Tests.Infrastructure;

/// <summary>
/// Holds the same SQL Server application lock the API acquires for a project, so two concurrent requests
/// can be queued behind it deterministically. Polling waits for a condition (both requests blocked); it is
/// not a timing sleep used to guess a race window.
/// </summary>
internal sealed class ProjectLockCoordinator : IAsyncDisposable
{
    private readonly SqlConnection _connection;
    private readonly SqlTransaction _transaction;
    private readonly string _resource;
    private bool _released;

    private ProjectLockCoordinator(SqlConnection connection, SqlTransaction transaction, string resource)
    {
        _connection = connection;
        _transaction = transaction;
        _resource = resource;
    }

    public static async Task<ProjectLockCoordinator> HoldAsync(TaskFlowApiFactory factory, Guid projectId)
    {
        var connectionString = factory.Services
            .GetRequiredService<IConfiguration>()
            .GetConnectionString("TaskFlowTests")
            ?? throw new InvalidOperationException("Connection string 'TaskFlowTests' is not configured.");

        var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted);

        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            DECLARE @result int;
            EXEC @result = sp_getapplock @Resource = @resource, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000;
            SELECT @result;
            """;
        var resource = $"TaskFlow:Project:{projectId:N}";
        var parameter = command.CreateParameter();
        parameter.ParameterName = "@resource";
        parameter.Value = resource;
        command.Parameters.Add(parameter);

        var result = Convert.ToInt32(await command.ExecuteScalarAsync());
        if (result < 0)
        {
            await transaction.DisposeAsync();
            await connection.DisposeAsync();
            throw new InvalidOperationException("Could not acquire the external project lock.");
        }

        return new ProjectLockCoordinator(connection, transaction, resource);
    }

    /// <summary>
    /// Waits until at least <paramref name="expectedBlocked"/> other sessions are blocked on a lock.
    /// </summary>
    public async Task WaitUntilBlockedAsync(int expectedBlocked, TimeSpan timeout)
    {
        // SQL Server stores application-lock resource descriptions as "0:[<first 32 chars>]:(<hash>)",
        // so the project resource is matched by its stable prefix instead of the full name.
        var resourcePrefix = $"0:[{_resource[..Math.Min(32, _resource.Length)]}]";
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                await using var command = _connection.CreateCommand();
                command.Transaction = _transaction;
                command.CommandText = """
                    SELECT COUNT(*)
                    FROM sys.dm_exec_requests AS requests
                    INNER JOIN sys.dm_tran_locks AS locks ON locks.request_session_id = requests.session_id
                    WHERE requests.session_id <> @@SPID
                      AND locks.resource_type = 'APPLICATION'
                      AND LEFT(locks.resource_description, LEN(@prefix)) = @prefix
                      AND locks.request_status = 'WAIT';
                    """;
                command.Parameters.AddWithValue("@prefix", resourcePrefix);
                var count = Convert.ToInt32(await command.ExecuteScalarAsync());
                if (count >= expectedBlocked)
                {
                    return;
                }
            }
            catch (SqlException ex)
            {
                throw new InvalidOperationException("The test login cannot observe lock waits; the concurrency test cannot prove contention.", ex);
            }

            await Task.Delay(10);
        }

        throw new TimeoutException($"Expected {expectedBlocked} requests to block on the project lock.");
    }

    public async Task ExecuteNonQueryAsync(string sql, params (string Name, object Value)[] parameters)
    {
        await using var command = _connection.CreateCommand();
        command.Transaction = _transaction;
        command.CommandText = sql;
        foreach (var parameter in parameters)
        {
            command.Parameters.AddWithValue(parameter.Name, parameter.Value);
        }

        await command.ExecuteNonQueryAsync();
    }

    public async Task ReleaseAsync()
    {
        if (_released)
        {
            return;
        }

        _released = true;
        await _transaction.CommitAsync();
        await _transaction.DisposeAsync();
        await _connection.DisposeAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (_released)
        {
            return;
        }

        _released = true;
        await _transaction.RollbackAsync();
        await _transaction.DisposeAsync();
        await _connection.DisposeAsync();
    }
}
