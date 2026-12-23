using System.Text.Json;
using System.Threading.RateLimiting;
using Microsoft.EntityFrameworkCore;
using TaskFlow.API;
using TaskFlow.API.Common;
using TaskFlow.API.Middleware;
using TaskFlow.Application;
using TaskFlow.Application.Rbac;
using TaskFlow.Infrastructure;
using TaskFlow.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

builder.Services
    .AddApi(builder.Configuration)
    .AddApplication()
    .AddInfrastructure(builder.Configuration);

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("auth", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1) }));
    options.OnRejected = async (context, cancellationToken) =>
    {
        context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        context.HttpContext.Response.ContentType = ApiProblem.ContentType;
        await context.HttpContext.Response.WriteAsync(
            JsonSerializer.Serialize(
                ApiProblem.Create(429, "rate.limited", "Too many requests.", context.HttpContext),
                JsonSerializerOptions.Web),
            cancellationToken);
    };
});

var app = builder.Build();

// Request logging wraps exception handling so the logged status reflects the final response.
app.UseMiddleware<RequestLoggingMiddleware>();
app.UseMiddleware<ExceptionHandlingMiddleware>();

if (app.Environment.IsDevelopment())
{
    // Apply migrations automatically (creates DB if it doesn't exist)
    if (app.Configuration.GetValue("Database:MigrateOnStartup", true))
    {
        using var scope = app.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        await dbContext.Database.MigrateAsync();
    }

    app.MapOpenApi();
    app.UseSwaggerUI(options => options.SwaggerEndpoint("/openapi/v1.json", "TaskFlow API"));
}

// Explicit one-time operator bootstrap, for example:
//   dotnet run --project src/TaskFlow.API -- --bootstrap-superadmin operator@example.com
// It assigns SuperAdmin to a named, verified, existing account and refuses to run once one exists.
var bootstrapIndex = Array.IndexOf(args, "--bootstrap-superadmin");
if (bootstrapIndex >= 0)
{
    var email = bootstrapIndex + 1 < args.Length ? args[bootstrapIndex + 1] : null;
    using var scope = app.Services.CreateScope();
    var bootstrap = scope.ServiceProvider.GetRequiredService<IRbacBootstrap>();
    var result = await bootstrap.BootstrapSuperAdminAsync(email, CancellationToken.None);
    if (result.IsSuccess)
    {
        Console.WriteLine("SuperAdmin bootstrap completed.");
    }
    else
    {
        Console.Error.WriteLine($"Bootstrap failed: {result.Error!.Code} - {result.Error.Message}");
        Environment.ExitCode = 1;
    }

    return;
}

app.UseHttpsRedirection();
app.UseRouting();
app.UseCors("Spa");
app.UseMiddleware<AnonymousEndpointAuthenticationMiddleware>();
app.UseAuthentication();
app.UseMiddleware<AuthenticationProblemMiddleware>();
app.UseMiddleware<AccessStateValidationMiddleware>();
app.UseRateLimiter();
app.UseAuthorization();
app.MapControllers();

app.Run();

public partial class Program;
