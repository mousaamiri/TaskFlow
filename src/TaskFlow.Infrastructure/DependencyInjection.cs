using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Auth;
using TaskFlow.Application.Common.Security;
using TaskFlow.Application.Rbac;
using TaskFlow.Infrastructure.Audit;
using TaskFlow.Infrastructure.Identity;
using TaskFlow.Infrastructure.Persistence;
using TaskFlow.Infrastructure.Rbac;
using TaskFlow.Infrastructure.Security;

namespace TaskFlow.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        // Validation runs at host start (ValidateOnStart) so it sees every configuration source, and again when
        // the context is built as a defensive guard. A syntactically valid but unreachable server is not rejected.
        services.AddSingleton<IValidateOptions<ConnectionStringOptions>, ConnectionStringOptionsValidator>();
        services.AddOptions<ConnectionStringOptions>()
            .Configure<IConfiguration>((options, config) =>
                options.TaskFlow = config.GetConnectionString(ConnectionStringGuard.ConnectionStringName))
            .ValidateOnStart();
        services.AddDbContext<TaskFlowDbContext>((provider, options) =>
            options.UseSqlServer(ConnectionStringGuard.Validate(provider.GetRequiredService<IConfiguration>())));
        // Data Protection protects the pending authenticator key at rest. A stable application name keeps the
        // purpose string identical across replicas; a shared persistent key ring is required when more than
        // one replica runs (configure DataProtection:KeysPath to a shared directory).
        var dataProtection = services.AddDataProtection().SetApplicationName("TaskFlow");
        var keysPath = configuration["DataProtection:KeysPath"];
        if (!string.IsNullOrWhiteSpace(keysPath))
        {
            dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keysPath));
        }

        services.AddSingleton<IValidateOptions<SessionCleanupOptions>, SessionCleanupOptionsValidator>();
        services.AddOptions<SessionCleanupOptions>()
            .Bind(configuration.GetSection(SessionCleanupOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<JwtOptions>, JwtOptionsValidator>();
        services.AddOptions<JwtOptions>()
            .Bind(configuration.GetSection(JwtOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<RefreshOptions>, RefreshOptionsValidator>();
        services.AddOptions<RefreshOptions>()
            .Bind(configuration.GetSection(RefreshOptions.SectionName))
            .ValidateOnStart();
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<JwtOptions>>((bearer, jwtOptions) =>
            {
                var jwt = jwtOptions.Value;
                bearer.MapInboundClaims = jwt.MapInboundClaims;
                bearer.IncludeErrorDetails = jwt.IncludeErrorDetails;
                bearer.SaveToken = false;
                bearer.Events = new JwtBearerEvents
                {
                    OnTokenValidated = context =>
                    {
                        if (!SubjectClaimValidator.IsValid(context.Principal))
                        {
                            context.Fail("Token does not contain a single valid subject claim.");
                            return Task.CompletedTask;
                        }

                        // Pure claim-shape validation belongs to the authentication event. The live account and
                        // version comparison runs in AccessStateValidationMiddleware so a database failure can
                        // surface as 500 rather than being converted into an authentication failure.
                        if (!AccessVersionClaimValidator.TryRead(context.Principal, out _))
                        {
                            context.Fail("Token does not contain a single valid access version claim.");
                        }

                        if (!SessionIdClaimValidator.TryRead(context.Principal, out _))
                        {
                            context.Fail("Token does not contain a single valid session id claim.");
                        }

                        return Task.CompletedTask;
                    },
                };
                bearer.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = jwt.Issuer,
                    ValidateAudience = true,
                    ValidAudience = jwt.Audience,
                    ValidateLifetime = true,
                    RequireExpirationTime = true,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKeys = jwt.SigningKeys.Select(JwtKeyMaterial.CreateValidationKey).ToList(),
                    ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
                    ClockSkew = TimeSpan.FromSeconds(jwt.ClockSkewSeconds),
                    RequireSignedTokens = true,
                    NameClaimType = jwt.NameClaimType,
                    RoleClaimType = jwt.RoleClaimType,
                    SaveSigninToken = false,
                    TryAllIssuerSigningKeys = false,
                };
            });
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
        services.AddScoped<ISessionService, SessionService>();
        services.AddScoped<ITokenService, JwtTokenService>();
        services.AddScoped<IUserClaimsProvider, UserClaimsProvider>();
        services.AddScoped<IAccessStateReader, AccessStateReader>();
        services.AddScoped<IAccessVersionService, AccessVersionService>();
        services.AddScoped<IAccountStatusService, AccountStatusService>();
        services.AddScoped<ITraceContext, HttpTraceContext>();
        services.AddScoped<IAuditLogWriter, AuditLogWriter>();
        services.AddScoped<ITwoFactorService, TwoFactorService>();
        services.AddScoped<IEmergencyRecoveryService, EmergencyRecoveryService>();
        services.AddScoped<ISessionCleanupService, SessionCleanupService>();
        services.AddHostedService<SessionCleanupHostedService>();
        services.AddScoped<IAccountMail, AccountMail>();
        services.AddScoped<IProjectRepository, ProjectRepository>();
        services.AddScoped<IProjectReader, ProjectReader>();
        services.AddScoped<IProjectMemberRepository, ProjectMemberRepository>();
        services.AddScoped<IProjectMemberReader, ProjectMemberReader>();
        services.AddScoped<IProjectAccessReader, ProjectAccessReader>();
        services.AddScoped<ITaskRepository, TaskRepository>();
        services.AddScoped<ITaskReader, TaskReader>();
        services.AddScoped<IDatabaseLock, SqlApplicationLock>();
        services.AddScoped<IUnitOfWork, UnitOfWork>();

        var maxGrantLifetimeDays = configuration.GetValue<int?>("Rbac:MaxGrantLifetimeDays")
            ?? RbacOptions.DefaultMaxGrantLifetimeDays;
        if (maxGrantLifetimeDays < RbacOptions.MinMaxGrantLifetimeDays
            || maxGrantLifetimeDays > RbacOptions.MaxMaxGrantLifetimeDays)
        {
            throw new InvalidOperationException(
                $"Rbac:MaxGrantLifetimeDays must be between {RbacOptions.MinMaxGrantLifetimeDays} and {RbacOptions.MaxMaxGrantLifetimeDays}.");
        }

        services.AddSingleton(new RbacOptions(maxGrantLifetimeDays));
        services.AddScoped<IPermissionService, PermissionService>();
        services.AddScoped<IRbacStore, RbacStore>();
        services.AddScoped<IRbacBootstrap, RbacBootstrap>();
        // Step-up assurance is bound to the current session's verified second factor (Phase 10). The
        // deny-all adapter is kept for reference only and is no longer registered.
        services.AddScoped<IPrivilegedAssurance, SessionTwoFactorAssurance>();

        return services;
    }
}
