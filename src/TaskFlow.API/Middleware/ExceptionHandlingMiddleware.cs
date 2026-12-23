using System.Text.Json;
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
        catch (Exception ex)
        {
            logger.LogError(ex, "Unhandled exception. TraceId={TraceId} Path={Path}", ApiProblem.TraceId(context), context.Request.Path);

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
