using Microsoft.Extensions.DependencyInjection;
using TaskFlow.Application.Projects;

namespace TaskFlow.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddScoped<ProjectService>();
        services.AddScoped<ProjectQueries>();

        return services;
    }
}
