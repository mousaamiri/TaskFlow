using System.Text.Json;
using TaskFlow.API.Common;

namespace TaskFlow.API.Middleware;

/// <summary>
/// Ensures authentication and authorization failures that reach the pipeline without a body
/// are returned as problem+json responses, preserving the status code and WWW-Authenticate header.
/// </summary>
internal sealed class AuthenticationProblemMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        await next(context);

        if (context.Response.HasStarted
            || context.Response.StatusCode is not (StatusCodes.Status401Unauthorized or StatusCodes.Status403Forbidden)
            || !string.IsNullOrEmpty(context.Response.ContentType))
        {
            return;
        }

        var (code, detail) = context.Response.StatusCode == StatusCodes.Status401Unauthorized
            ? ("auth.unauthorized", "Authentication is required.")
            : ("auth.forbidden", "Access is denied.");

        context.Response.ContentType = ApiProblem.ContentType;

        var problem = ApiProblem.Create(context.Response.StatusCode, code, detail, context);
        var payload = JsonSerializer.Serialize(problem, JsonSerializerOptions.Web);

        await context.Response.WriteAsync(payload, context.RequestAborted);
    }
}
