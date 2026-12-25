using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using TaskFlow.Infrastructure.Persistence;

namespace TaskFlow.API.Health;

/// <summary>
/// Readiness probe that verifies the already-registered <see cref="TaskFlowDbContext"/> can open its
/// connection and execute a trivial query. The result deliberately carries no connection string, SQL text,
/// server name or provider exception message so the public readiness endpoint cannot leak infrastructure detail.
/// </summary>
public sealed class DatabaseReadinessHealthCheck(TaskFlowDbContext dbContext) : IHealthCheck
{
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(5);

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(ProbeTimeout);

        DbConnection? connection = null;
        var openedHere = false;

        try
        {
            connection = dbContext.Database.GetDbConnection();
            if (connection.State != ConnectionState.Open)
            {
                await connection.OpenAsync(timeout.Token);
                openedHere = true;
            }

            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT 1";
            await command.ExecuteScalarAsync(timeout.Token);

            return HealthCheckResult.Healthy("Database connection is ready.");
        }
        catch (Exception)
        {
            // Never surface the exception, connection string, SQL text or server name in the report.
            return HealthCheckResult.Unhealthy("Database connection is not ready.");
        }
        finally
        {
            if (openedHere && connection is not null)
            {
                try
                {
                    await connection.CloseAsync();
                }
                catch (Exception)
                {
                    // Closing a probe connection must never turn a health result into an unhandled failure.
                }
            }
        }
    }
}
