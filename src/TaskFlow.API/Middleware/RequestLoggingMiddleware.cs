using System.Diagnostics;
using Microsoft.AspNetCore.Routing;

namespace TaskFlow.API.Middleware;

/// <summary>
/// Writes one structured log line per request: trace id, HTTP method, route template,
/// status code and elapsed time. It deliberately never logs headers, query strings,
/// request/response bodies or connection strings.
/// </summary>
internal sealed class RequestLoggingMiddleware(RequestDelegate next, ILogger<RequestLoggingMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var startedAt = Stopwatch.GetTimestamp();

        try
        {
            await next(context);
        }
        finally
        {
            var elapsedMs = Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds;
            var routeTemplate = (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? "unmatched";

            logger.LogInformation(
                "HTTP {Method} {RouteTemplate} responded {StatusCode} in {ElapsedMs:F1} ms (TraceId={TraceId})",
                context.Request.Method,
                routeTemplate,
                context.Response.StatusCode,
                elapsedMs,
                context.TraceIdentifier);
        }
    }
}
