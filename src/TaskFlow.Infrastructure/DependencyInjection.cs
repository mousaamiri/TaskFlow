using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow.Application.Abstractions;
using TaskFlow.Infrastructure.Persistence;

namespace TaskFlow.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("TaskFlow")
            ?? throw new InvalidOperationException("Connection string 'TaskFlow' is not configured.");

        services.AddDbContext<TaskFlowDbContext>(options => options.UseSqlServer(connectionString));
        services.AddScoped<IProjectRepository, ProjectRepository>();
        services.AddScoped<IProjectReader, ProjectReader>();
        services.AddScoped<IUnitOfWork, UnitOfWork>();

        return services;
    }
}
