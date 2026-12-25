using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TaskFlow.API.Middleware;
using TaskFlow.API.Tests.Infrastructure;

namespace TaskFlow.API.Tests.Phase12;

/// <summary>
/// Error-contract and trace-correlation coverage: the exception middleware returns a generic problem+json body
/// carrying the request trace id and never the exception text, the request logger emits one structured line per
/// request, and the real pipeline preserves the same contract end to end.
/// </summary>
public sealed class Phase12ErrorContractApiTests
{
    private const string SensitiveExceptionMessage =
        "SELECT * FROM Users WHERE Email = 'admin@example.com'; password=SuperSecret123! " +
        "at C:\\src\\TaskFlow\\Users.cs:line 42";

    [Fact]
    public async Task Exception_handling_middleware_returns_generic_problem_with_trace_id_and_no_leak()
    {
        var context = new DefaultHttpContext
        {
            TraceIdentifier = "phase12-trace-001",
        };
        context.Response.Body = new MemoryStream();
        var logger = new CapturingLogger<ExceptionHandlingMiddleware>();
        var middleware = new ExceptionHandlingMiddleware(
            _ => throw new InvalidOperationException(SensitiveExceptionMessage),
            logger);

        await middleware.InvokeAsync(context);

        Assert.Equal(StatusCodes.Status500InternalServerError, context.Response.StatusCode);
        Assert.Equal("application/problem+json", context.Response.ContentType);

        context.Response.Body.Position = 0;
        using var reader = new StreamReader(context.Response.Body);
        var body = await reader.ReadToEndAsync();

        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;
        Assert.Equal("server.error", root.GetProperty("code").GetString());
        Assert.Equal("phase12-trace-001", root.GetProperty("traceId").GetString());
        Assert.Equal("An unexpected error occurred.", root.GetProperty("detail").GetString());

        Assert.DoesNotContain("SELECT", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Users", body, StringComparison.Ordinal);
        Assert.DoesNotContain("password", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SuperSecret123", body, StringComparison.Ordinal);
        Assert.DoesNotContain("admin@example.com", body, StringComparison.Ordinal);
        Assert.DoesNotContain("C:\\src", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Users.cs", body, StringComparison.Ordinal);
        Assert.DoesNotContain("InvalidOperationException", body, StringComparison.Ordinal);
        Assert.DoesNotContain(" at ", body, StringComparison.Ordinal);

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Contains("TraceId=phase12-trace-001", entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("SELECT", entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("SuperSecret123", entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("password", entry.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SELECT", entry.StateText, StringComparison.Ordinal);
        Assert.DoesNotContain("SuperSecret123", entry.StateText, StringComparison.Ordinal);
        Assert.DoesNotContain("password", entry.StateText, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(entry.Exception);
    }

    [Fact]
    public async Task Exception_handling_middleware_in_production_logs_only_the_exception_type_and_never_the_message()
    {
        var context = new DefaultHttpContext
        {
            TraceIdentifier = "phase12-trace-004",
            RequestServices = new ProductionEnvironmentServices(),
        };
        context.Response.Body = new MemoryStream();
        var logger = new CapturingLogger<ExceptionHandlingMiddleware>();
        var middleware = new ExceptionHandlingMiddleware(
            _ => throw new InvalidOperationException(SensitiveExceptionMessage),
            logger);

        await middleware.InvokeAsync(context);

        Assert.Equal(StatusCodes.Status500InternalServerError, context.Response.StatusCode);
        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Contains("TraceId=phase12-trace-004", entry.Message, StringComparison.Ordinal);
        Assert.Contains("ExceptionType=InvalidOperationException", entry.Message, StringComparison.Ordinal);
        Assert.Null(entry.Exception);
        var text = $"{entry.Message}\n{entry.StateText}\n{entry.Exception}";
        Assert.DoesNotContain("SELECT", text, StringComparison.Ordinal);
        Assert.DoesNotContain("SuperSecret123", text, StringComparison.Ordinal);
        Assert.DoesNotContain("password", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("admin@example.com", text, StringComparison.Ordinal);
        Assert.DoesNotContain("C:\\src", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Users.cs", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Request_logging_middleware_logs_method_route_status_elapsed_and_trace_id()
    {
        var context = new DefaultHttpContext
        {
            TraceIdentifier = "phase12-trace-002",
        };
        context.Request.Method = HttpMethods.Post;
        context.SetEndpoint(new RouteEndpoint(
            _ => Task.CompletedTask,
            RoutePatternFactory.Parse("/api/projects/{projectId}/tasks"),
            order: 0,
            metadata: null,
            displayName: "phase12-test"));
        var logger = new CapturingLogger<RequestLoggingMiddleware>();
        var middleware = new RequestLoggingMiddleware(
            _ =>
            {
                context.Response.StatusCode = StatusCodes.Status201Created;
                return Task.CompletedTask;
            },
            logger);

        await middleware.InvokeAsync(context);

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Information, entry.Level);
        Assert.Contains("POST", entry.Message, StringComparison.Ordinal);
        Assert.Contains("/api/projects/{projectId}/tasks", entry.Message, StringComparison.Ordinal);
        Assert.Contains("201", entry.Message, StringComparison.Ordinal);
        Assert.Contains(" ms", entry.Message, StringComparison.Ordinal);
        Assert.Contains("TraceId=phase12-trace-002", entry.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Request_logging_middleware_uses_unmatched_when_no_endpoint_was_selected()
    {
        var context = new DefaultHttpContext
        {
            TraceIdentifier = "phase12-trace-003",
        };
        context.Request.Method = HttpMethods.Get;
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        var logger = new CapturingLogger<RequestLoggingMiddleware>();
        var middleware = new RequestLoggingMiddleware(_ => Task.CompletedTask, logger);

        await middleware.InvokeAsync(context);

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Information, entry.Level);
        Assert.Contains("GET", entry.Message, StringComparison.Ordinal);
        Assert.Contains("unmatched", entry.Message, StringComparison.Ordinal);
        Assert.Contains("404", entry.Message, StringComparison.Ordinal);
        Assert.Contains("TraceId=phase12-trace-003", entry.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Real_pipeline_returns_generic_500_without_leaking_internals()
    {
        var capture = new CapturingLoggerProvider();
        using var inner = new WebApplicationFactory<Program>();
        using var host = inner.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("Database:MigrateOnStartup", "false");
            JwtTestConfiguration.Apply(builder);
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:TaskFlow"] =
                        "Server=127.0.0.1,1;Database=TaskFlow;User Id=sa;Password=Not-A-Real-Secret-123!;TrustServerCertificate=True",
                    ["SessionCleanup:Enabled"] = "false",
                }));
            builder.ConfigureServices(services =>
            {
                services.AddControllers().AddApplicationPart(typeof(Phase12ThrowingController).Assembly);
                services.AddSingleton<ILoggerProvider>(capture);
            });
        });

        using var client = host.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
        });
        using var response = await client.GetAsync("/api/phase12-test/throw");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        var body = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;
        Assert.Equal("server.error", root.GetProperty("code").GetString());
        var traceId = root.GetProperty("traceId").GetString();
        Assert.False(string.IsNullOrWhiteSpace(traceId));

        Assert.DoesNotContain("SELECT", body, StringComparison.Ordinal);
        Assert.DoesNotContain("password", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SuperSecret123", body, StringComparison.Ordinal);
        Assert.DoesNotContain("admin@example.com", body, StringComparison.Ordinal);
        Assert.DoesNotContain("C:\\src", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Users.cs", body, StringComparison.Ordinal);
        Assert.DoesNotContain("InvalidOperationException", body, StringComparison.Ordinal);
        Assert.DoesNotContain(" at ", body, StringComparison.Ordinal);

        // The production diagnostic log carries the same trace id as the response, the exception type only, and
        // none of the raw exception text (SQL, password, email, stack frame).
        var middlewareEntry = Assert.Single(
            capture.Entries,
            entry => entry.Category == typeof(ExceptionHandlingMiddleware).FullName);
        Assert.Equal(LogLevel.Error, middlewareEntry.Level);
        Assert.Contains($"TraceId={traceId}", middlewareEntry.Message, StringComparison.Ordinal);
        Assert.Contains("ExceptionType=InvalidOperationException", middlewareEntry.Message, StringComparison.Ordinal);
        Assert.Null(middlewareEntry.Exception);
        foreach (var entry in capture.Entries)
        {
            var text = $"{entry.Message}\n{entry.StateText}\n{entry.Exception}";
            Assert.DoesNotContain("SELECT", text, StringComparison.Ordinal);
            Assert.DoesNotContain("SuperSecret123", text, StringComparison.Ordinal);
            Assert.DoesNotContain("admin@example.com", text, StringComparison.Ordinal);
            Assert.DoesNotContain("C:\\src", text, StringComparison.Ordinal);
            Assert.DoesNotContain("Users.cs", text, StringComparison.Ordinal);
        }
    }

    private sealed record CapturedEntry(
        LogLevel Level,
        string Message,
        string StateText,
        Exception? Exception);

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<CapturedEntry> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Entries.Add(new CapturedEntry(
                logLevel,
                formatter(state, exception),
                state is null ? string.Empty : state.ToString() ?? string.Empty,
                exception));
        }
    }

    private sealed record CapturedLog(
        LogLevel Level,
        string Category,
        string Message,
        string StateText,
        Exception? Exception);

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public List<CapturedLog> Entries { get; } = [];

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(categoryName, Entries);

        public void Dispose()
        {
        }

        private sealed class CapturingLogger(string category, List<CapturedLog> entries) : ILogger
        {
            private readonly object _gate = new();

            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                lock (_gate)
                {
                    entries.Add(new CapturedLog(
                        logLevel,
                        category,
                        formatter(state, exception),
                        state is null ? string.Empty : state.ToString() ?? string.Empty,
                        exception));
                }
            }
        }
    }

    private sealed class ProductionEnvironmentServices : IServiceProvider
    {
        public object? GetService(Type serviceType) =>
            serviceType == typeof(IHostEnvironment) ? new ProductionHostEnvironment() : null;
    }

    private sealed class ProductionHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Production";
        public string ApplicationName { get; set; } = "TaskFlow.API.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}

/// <summary>Test-only controller registered through <c>AddApplicationPart</c>; never part of the product.</summary>
[ApiController]
[AllowAnonymous]
[Route("api/phase12-test")]
public sealed class Phase12ThrowingController : ControllerBase
{
    [HttpGet("throw")]
    public IActionResult Throw()
    {
        _ = HttpContext.Request.Method;
        throw new InvalidOperationException(
            "SELECT * FROM Users WHERE Email = 'admin@example.com'; password=SuperSecret123! " +
            "at C:\\src\\TaskFlow\\Users.cs:line 42");
    }
}
