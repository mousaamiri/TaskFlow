using System.Text.Json;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using TaskFlow.API.Common;

namespace TaskFlow.API.Middleware;

/// <summary>Turns unexpected failures into a generic problem response without leaking internals.</summary>
internal sealed class ExceptionHandlingMiddleware(RequestDelegate next, ILogger<ExceptionHandlingMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            // Client went away; nothing useful can be sent.
        }
        catch (AntiforgeryValidationException)
        {
            if (context.Response.HasStarted)
            {
                throw;
            }

            context.Response.Clear();
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            context.Response.ContentType = ApiProblem.ContentType;
            var problem = ApiProblem.Create(
                StatusCodes.Status400BadRequest,
                "auth.csrf_invalid",
                "The anti-forgery token is missing or invalid.",
                context);
            await context.Response.WriteAsync(
                JsonSerializer.Serialize(problem, JsonSerializerOptions.Web),
                context.RequestAborted);
        }
        catch (Exception ex)
        {
            var environment = context.RequestServices?.GetService<IHostEnvironment>();
            if (environment?.IsProduction() == true)
            {
                // Production diagnostics keep the correlation id and the exception type only; the raw message and
                // stack trace can carry SQL, connection strings or other internal details.
                logger.LogError(
                    "Unhandled exception. TraceId={TraceId} Path={Path} ExceptionType={ExceptionType}",
                    ApiProblem.TraceId(context),
                    context.Request.Path,
                    ex.GetType().Name);
            }
            else
            {
                logger.LogError(ex, "Unhandled exception. TraceId={TraceId} Path={Path}", ApiProblem.TraceId(context), context.Request.Path);
            }

            if (context.Response.HasStarted)
            {
                throw;
            }

            context.Response.Clear();
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            context.Response.ContentType = ApiProblem.ContentType;

            var problem = ApiProblem.Create(
                StatusCodes.Status500InternalServerError,
                "server.error",
                "An unexpected error occurred.",
                context);

            await context.Response.WriteAsync(
                JsonSerializer.Serialize(problem, JsonSerializerOptions.Web),
                context.RequestAborted);
        }
    }
}
