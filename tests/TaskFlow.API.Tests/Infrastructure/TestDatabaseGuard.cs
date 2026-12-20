using Microsoft.Data.SqlClient;

namespace TaskFlow.API.Tests.Infrastructure;

internal static class TestDatabaseGuard
{
    private const string AllowedDatabase = "TaskFlow_Tests";

    internal static void Validate(string? testConnection, string? appConnection)
    {
        if (string.IsNullOrWhiteSpace(testConnection) || string.IsNullOrWhiteSpace(appConnection))
        {
            throw new InvalidOperationException("Both application and test database settings are required.");
        }

        try
        {
            var test = new SqlConnectionStringBuilder(testConnection);
            var app = new SqlConnectionStringBuilder(appConnection);
            ValidateDatabase(test.InitialCatalog);
            if (string.IsNullOrWhiteSpace(test.DataSource) || !string.IsNullOrEmpty(test.AttachDBFilename)
                || string.IsNullOrWhiteSpace(app.InitialCatalog)
                || string.Equals(app.InitialCatalog.Trim(), AllowedDatabase, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Use a separate, explicitly named test database without file attachment.");
            }
        }
        catch (Exception error) when (error is ArgumentException or FormatException or OverflowException)
        {
            throw new InvalidOperationException("Invalid database configuration for integration tests.");
        }
    }

    internal static void ValidateDatabase(string? database)
    {
        if (!string.Equals(database, AllowedDatabase, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Integration tests require a dedicated TaskFlow_Tests database.");
        }
    }
}
