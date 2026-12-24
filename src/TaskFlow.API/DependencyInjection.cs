using Mapster;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using TaskFlow.API.Authentication;
using TaskFlow.API.Authorization;
using TaskFlow.API.Common;
using TaskFlow.API.Mapping;
using TaskFlow.API.OpenApi;
using TaskFlow.Application;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Authorization;

namespace TaskFlow.API;

public static class DependencyInjection
{
    public static IServiceCollection AddApi(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddControllersWithViews()
            .ConfigureApiBehaviorOptions(options =>
            {
                options.InvalidModelStateResponseFactory = context =>
                {
                    var problem = ApiProblem.Create(
                        StatusCodes.Status400BadRequest,
                        "request.invalid",
                        "The request is invalid.",
                        context.HttpContext);

                    problem.Extensions["errors"] = context.ModelState
                        .Where(entry => entry.Value is not null && entry.Value.Errors.Count > 0)
                        .ToDictionary(
                            entry => entry.Key,
                            entry => entry.Value!.Errors.Select(e => e.ErrorMessage).ToArray());

                    return new ObjectResult(problem)
                    {
                        StatusCode = StatusCodes.Status400BadRequest,
                        ContentTypes = { ApiProblem.ContentType },
                    };
                };
            });
        services.Configure<MvcOptions>(options => options.Filters.Add<AntiforgeryProblemResultFilter>());

        services.AddAuthorization(options =>
        {
            options.DefaultPolicy = new AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser()
                .Build();
        });
        services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
        services.AddScoped<IAuthorizationHandler, PermissionAuthorizationHandler>();
        services.AddScoped<IAuthorizationHandler, ResourceAuthorizationHandler>();
        services.AddScoped<IResourceAccess, ResourceAccessAdapter>();
        services.AddScoped<ICurrentUser, CurrentUser>();

        services.AddOpenApi(options =>
        {
            options.AddDocumentTransformer<BearerSecurityOpenApiTransformer>();
            options.AddOperationTransformer<BearerSecurityOpenApiTransformer>();
            options.AddOperationTransformer<ProjectConcurrencyOpenApiTransformer>();
            options.AddDocumentTransformer<RefreshSessionOpenApiTransformer>();
            options.AddOperationTransformer<RefreshSessionOpenApiTransformer>();
            options.AddOperationTransformer<TwoFactorOpenApiTransformer>();
        });
        services.AddSingleton(TimeProvider.System);

        services.AddSingleton<IValidateOptions<RefreshCookieOptions>, RefreshCookieOptionsValidator>();
        services.AddOptions<RefreshCookieOptions>()
            .Bind(configuration.GetSection(RefreshCookieOptions.SectionName))
            .ValidateOnStart();
        services.AddScoped<RefreshCookieService>();

        services.AddSingleton<IValidateOptions<CorsOptions>, CorsOptionsValidator>();
        services.AddOptions<CorsOptions>()
            .Bind(configuration.GetSection(CorsOptions.SectionName))
            .ValidateOnStart();
        var allowedOrigins = configuration.GetSection($"{CorsOptions.SectionName}:AllowedOrigins").Get<string[]>() ?? [];
        services.AddCors(options =>
        {
            options.AddPolicy("Spa", policy =>
            {
                if (allowedOrigins.Length > 0)
                {
                    policy.WithOrigins(allowedOrigins)
                        .AllowCredentials()
                        .WithHeaders("Authorization", "Content-Type", "X-CSRF-TOKEN", "If-Match")
                        .WithExposedHeaders("ETag")
                        .WithMethods("GET", "POST", "PUT", "DELETE");
                }
            });
        });

        var refreshCookieSettings = new RefreshCookieOptions();
        configuration.GetSection(RefreshCookieOptions.SectionName).Bind(refreshCookieSettings);
        var antiforgerySameSite = Enum.Parse<SameSiteMode>(refreshCookieSettings.SameSite, ignoreCase: true);
        services.AddAntiforgery(options =>
        {
            options.HeaderName = "X-CSRF-TOKEN";
            options.Cookie.Name = "__Secure-tf_csrf";
            options.Cookie.HttpOnly = true;
            // SameAsRequest keeps local HTTP development/tests working; production is HTTPS so the cookie is
            // still Secure. SameSite follows the refresh-cookie topology so a cross-site SPA keeps sending it.
            options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
            options.Cookie.SameSite = antiforgerySameSite;
            options.Cookie.Path = "/api/auth";
        });

        services.AddMapster();
        services.AddSingleton(_ =>
        {
            var config = new TypeAdapterConfig();
            config.Scan(typeof(ApiMappingConfig).Assembly, ApplicationAssemblyReference.Assembly);
            return config;
        });

        return services;
    }
}
