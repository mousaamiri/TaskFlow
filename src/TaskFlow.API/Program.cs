using System.Text.Json;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using TaskFlow.API;
using TaskFlow.API.Common;
using TaskFlow.API.Health;
using TaskFlow.API.Middleware;
using TaskFlow.Application;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Rbac;
using TaskFlow.Infrastructure;
using TaskFlow.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

builder.Services
    .AddApi(builder.Configuration)
    .AddApplication()
    .AddInfrastructure(builder.Configuration);

builder.Services.AddTaskFlowHealthChecks();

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

// Explicit one-time operator emergency recovery for an administrator who lost every second factor, for example:
//   dotnet run --project src/TaskFlow.API -- --emergency-recovery-2fa operator@example.com --reason "lost device"
// It runs only in the trusted operational environment, requires interactive confirmation, invalidates the old
// authenticator and recovery codes, revokes every session and challenge, and prints a one-time re-enrollment
// authorization to the operator console. It never issues a token or changes roles, password or active status.

// Audit rows written outside an HTTP request carry a random per-run trace id so the rows of one operator
// invocation can be correlated without recording who ran it or on which machine (no personal data in audit).
static string BuildCliAuditTraceId() => $"cli:{Guid.NewGuid():N}";

var emergencyIndex = Array.IndexOf(args, "--emergency-recovery-2fa");
if (emergencyIndex >= 0)
{
    var email = emergencyIndex + 1 < args.Length ? args[emergencyIndex + 1] : null;
    var reasonIndex = Array.IndexOf(args, "--reason");
    var reason = reasonIndex >= 0 && reasonIndex + 1 < args.Length ? args[reasonIndex + 1] : null;
    using var scope = app.Services.CreateScope();
    scope.ServiceProvider.GetRequiredService<ITraceContext>().SetAmbientTraceId(BuildCliAuditTraceId());
    var emergency = scope.ServiceProvider.GetRequiredService<IEmergencyRecoveryService>();
    var outcome = await emergency.ExecuteAsync(
        email,
        reason,
        prompt =>
        {
            Console.Write(prompt);
            var answer = Console.ReadLine();
            return string.Equals(answer?.Trim(), "YES", StringComparison.Ordinal);
        },
        CancellationToken.None);
    if (outcome.Succeeded)
    {
        Console.WriteLine("Emergency 2FA recovery completed. One-time re-enrollment authorization (shown once):");
        Console.WriteLine(outcome.RecoveryAuthorization);
    }
    else
    {
        Console.Error.WriteLine($"Emergency recovery failed: {outcome.ErrorCode} - {outcome.ErrorMessage}");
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
app.MapHealthChecks(HealthEndpointPaths.Live, new HealthCheckOptions
{
    Predicate = _ => false,
    AllowCachingResponses = false,
    ResponseWriter = HealthResponseWriter.WriteAsync,
}).AllowAnonymous();
app.MapHealthChecks(HealthEndpointPaths.Ready, new HealthCheckOptions
{
    Predicate = registration => registration.Name == HealthCheckNames.DatabaseReadiness,
    AllowCachingResponses = false,
    ResponseWriter = HealthResponseWriter.WriteAsync,
}).AllowAnonymous();

app.Run();

public partial class Program;
