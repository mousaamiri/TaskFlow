using Microsoft.AspNetCore.Mvc;
using TaskFlow.API.Authentication;
using TaskFlow.API.Common;
using TaskFlow.API.OpenApi;
using TaskFlow.Application.Abstractions;

namespace TaskFlow.API;

public static class DependencyInjection
{
    public static IServiceCollection AddApi(this IServiceCollection services)
    {
        services.AddControllers()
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

        services.AddAuthorization();
        services.AddScoped<ICurrentUser, CurrentUser>();

        services.AddOpenApi(options =>
        {
            options.AddDocumentTransformer<BearerSecurityOpenApiTransformer>();
            options.AddOperationTransformer<BearerSecurityOpenApiTransformer>();
            options.AddOperationTransformer<ProjectConcurrencyOpenApiTransformer>();
        });
        services.AddSingleton(TimeProvider.System);

        return services;
    }
}
