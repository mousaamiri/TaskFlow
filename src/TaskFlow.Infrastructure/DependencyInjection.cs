using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Auth;
using TaskFlow.Infrastructure.Identity;
using TaskFlow.Infrastructure.Persistence;

namespace TaskFlow.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("TaskFlow")
            ?? throw new InvalidOperationException("Connection string 'TaskFlow' is not configured.");

        services.AddDbContext<TaskFlowDbContext>(options => options.UseSqlServer(connectionString));
        services.AddDataProtection();
        services.AddAuthentication();
        services.AddHttpContextAccessor();
        services.AddIdentityCore<ApplicationUser>(options =>
        {
            options.User.RequireUniqueEmail = true;
            options.Password.RequiredLength = 12;
            options.Lockout.MaxFailedAccessAttempts = 5;
            options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
            options.SignIn.RequireConfirmedEmail = true;
            options.Tokens.PasswordResetTokenProvider = "TaskFlowReset";
        }).AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<TaskFlowDbContext>()
            .AddSignInManager()
            .AddDefaultTokenProviders()
            .AddTokenProvider<ResetProvider>("TaskFlowReset");
        services.Configure<DataProtectionTokenProviderOptions>(o => o.TokenLifespan = TimeSpan.FromHours(24));
        services.AddScoped<IAccountService, AccountService>();
        services.AddScoped<IAccountMail, AccountMail>();
        services.AddScoped<IProjectRepository, ProjectRepository>();
        services.AddScoped<IProjectReader, ProjectReader>();
        services.AddScoped<IUnitOfWork, UnitOfWork>();

        return services;
    }
}
