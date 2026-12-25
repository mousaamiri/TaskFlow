using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;

namespace TaskFlow.Infrastructure.Security;

/// <summary>
/// Validates the SQL Server connection string at startup so a missing or malformed value stops the host
/// before it accepts requests. Only the configuration key is named in an error; the value itself is never
/// echoed. Validation is purely syntactic: an unreachable server is a transient dependency outage, not
/// invalid configuration, so no connectivity check is performed here.
/// </summary>
internal static class ConnectionStringGuard
{
    public const string ConnectionStringName = "TaskFlow";
    public const string ConfigurationKey = "ConnectionStrings:TaskFlow";

    public static string Validate(IConfiguration configuration) =>
        Validate(configuration.GetConnectionString(ConnectionStringName));

    public static string Validate(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException($"Connection string '{ConfigurationKey}' is not configured.");
        }

        SqlConnectionStringBuilder builder;
        try
        {
            builder = new SqlConnectionStringBuilder(connectionString);
        }
        catch (Exception exception) when (exception is ArgumentException or FormatException or OverflowException
            or KeyNotFoundException)
        {
            // Deliberately no inner exception: the builder's own message is not guaranteed to avoid echoing
            // fragments of the rejected value, and this message may be logged or shown to an operator.
            throw new InvalidOperationException(
                $"Connection string '{ConfigurationKey}' is not a valid SQL Server connection string.");
        }

        if (string.IsNullOrWhiteSpace(builder.DataSource) || string.IsNullOrWhiteSpace(builder.InitialCatalog))
        {
            throw new InvalidOperationException(
                $"Connection string '{ConfigurationKey}' must specify both a server and a database.");
        }

        if (!string.IsNullOrEmpty(builder.AttachDBFilename))
        {
            throw new InvalidOperationException(
                $"Connection string '{ConfigurationKey}' must not use AttachDBFilename.");
        }

        return connectionString;
    }
}
