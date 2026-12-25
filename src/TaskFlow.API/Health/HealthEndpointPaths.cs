namespace TaskFlow.API.Health;

/// <summary>
/// Public health endpoint paths. Liveness proves only that the process is running; readiness additionally
/// requires the database dependency to be reachable.
/// </summary>
public static class HealthEndpointPaths
{
    public const string Live = "/health/live";

    public const string Ready = "/health/ready";
}
