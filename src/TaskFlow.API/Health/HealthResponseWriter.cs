using System.Text.Json;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace TaskFlow.API.Health;

/// <summary>
/// Writes the minimal public health body. Only the overall status is exposed; entries, descriptions,
/// exception data and dependency names are never serialized.
/// </summary>
public static class HealthResponseWriter
{
    public static Task WriteAsync(HttpContext context, HealthReport report)
    {
        context.Response.StatusCode = report.Status == HealthStatus.Healthy
            ? StatusCodes.Status200OK
            : StatusCodes.Status503ServiceUnavailable;
        context.Response.ContentType = "application/json";

        var payload = JsonSerializer.Serialize(new { status = report.Status.ToString() });
        return context.Response.WriteAsync(payload, context.RequestAborted);
    }
}
