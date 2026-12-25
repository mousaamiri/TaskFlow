namespace TaskFlow.API.Health;

/// <summary>
/// Stable identifiers shared between the health-check registration and the endpoint mapping in
/// <c>Program.cs</c>.
/// </summary>
public static class HealthCheckNames
{
    /// <summary>Name of the readiness check that probes the SQL Server database.</summary>
    public const string DatabaseReadiness = "database";

    /// <summary>Tag applied to checks that gate readiness rather than liveness.</summary>
    public const string ReadinessTag = "ready";
}
