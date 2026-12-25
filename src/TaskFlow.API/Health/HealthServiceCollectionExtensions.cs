using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace TaskFlow.API.Health;

/// <summary>
/// Registers the TaskFlow health checks. The coordinator maps <see cref="HealthEndpointPaths.Live"/> and
/// <see cref="HealthEndpointPaths.Ready"/> with <c>MapHealthChecks</c> and <see cref="HealthResponseWriter"/>.
/// </summary>
public static class HealthServiceCollectionExtensions
{
    public static IServiceCollection AddTaskFlowHealthChecks(this IServiceCollection services)
    {
        services.AddHealthChecks()
            .AddCheck<DatabaseReadinessHealthCheck>(
                HealthCheckNames.DatabaseReadiness,
                failureStatus: HealthStatus.Unhealthy,
                tags: [HealthCheckNames.ReadinessTag]);

        return services;
    }
}
