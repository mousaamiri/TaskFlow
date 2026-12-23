using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using TaskFlow.API.Tests.Infrastructure;

namespace TaskFlow.API.Tests;

public sealed class OpenApiDocumentTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public OpenApiDocumentTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory;
    }

    private const string IfMatchDescription =
        "Copy the ETag returned by GET /api/projects/{id}, including the surrounding double quotes.";

    private WebApplicationFactory<Program> CreateHost() =>
        _factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("Database:MigrateOnStartup", "false");
            builder.UseSetting("ConnectionStrings:TaskFlow", "Server=localhost;Database=OpenApiOnly;Integrated Security=True;TrustServerCertificate=True");
            JwtTestConfiguration.Apply(builder);
        });

    [Fact]
    public async Task OpenApi_document_documents_project_concurrency_headers()
    {
        using var host = CreateHost();
        using var client = host.CreateClient();
        var response = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var paths = document.RootElement.GetProperty("paths");
        var projectById = paths.GetProperty("/api/projects/{id}");

        AssertIfMatchHeader(projectById.GetProperty("put"));
        AssertIfMatchHeader(projectById.GetProperty("delete"));
        AssertETagResponseHeader(projectById.GetProperty("get"));

        Assert.Empty(FindHeaderParameters(projectById.GetProperty("get"), "If-Match"));

        var projectList = paths.GetProperty("/api/projects");
        var names = projectList.GetProperty("get").GetProperty("parameters").EnumerateArray()
            .Select(parameter => parameter.GetProperty("name").GetString()).ToArray();
        Assert.Contains("offset", names);
        Assert.Contains("pageSize", names);
        Assert.DoesNotContain("page", names);
        Assert.DoesNotContain("rowVersion", document.RootElement.GetProperty("components").GetProperty("schemas").GetRawText());
        Assert.Empty(FindHeaderParameters(projectList.GetProperty("get"), "If-Match"));
        Assert.Empty(FindHeaderParameters(projectList.GetProperty("post"), "If-Match"));

        var membersPost = paths.GetProperty("/api/projects/{projectId}/members").GetProperty("post");
        var memberIfMatch = Assert.Single(FindHeaderParameters(membersPost, "If-Match"));
        Assert.False(
            memberIfMatch.TryGetProperty("required", out var required)
            && required.GetBoolean());
        Assert.Equal("string", memberIfMatch.GetProperty("schema").GetProperty("type").GetString());
    }

    [Fact]
    public async Task OpenApi_document_documents_bearer_authentication()
    {
        using var host = CreateHost();
        using var client = host.CreateClient();
        var response = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = document.RootElement;

        var bearer = root.GetProperty("components").GetProperty("securitySchemes").GetProperty("Bearer");
        Assert.Equal("http", bearer.GetProperty("type").GetString());
        Assert.Equal("bearer", bearer.GetProperty("scheme").GetString());
        Assert.Equal("JWT", bearer.GetProperty("bearerFormat").GetString());

        var paths = root.GetProperty("paths");
        var meGet = paths.GetProperty("/api/me").GetProperty("get");
        Assert.Contains(
            meGet.GetProperty("security").EnumerateArray(),
            requirement => requirement.TryGetProperty("Bearer", out _));
        Assert.True(meGet.GetProperty("responses").TryGetProperty("200", out _));
        Assert.True(meGet.GetProperty("responses").TryGetProperty("401", out _));
        AssertProblemDetailsResponse(meGet, "401");

        var meSchema = root.GetProperty("components").GetProperty("schemas").GetProperty("MeResponse");
        var meProperties = meSchema.GetProperty("properties");
        Assert.True(meProperties.TryGetProperty("userId", out _));
        Assert.True(meProperties.TryGetProperty("userName", out _));
        Assert.True(meProperties.TryGetProperty("isAuthenticated", out _));
        Assert.True(meProperties.TryGetProperty("roles", out _));
        Assert.True(meProperties.TryGetProperty("claims", out _));

        var loginPost = paths.GetProperty("/api/auth/login").GetProperty("post");
        Assert.True(loginPost.GetProperty("responses").TryGetProperty("200", out _));
        AssertProblemDetailsResponse(loginPost, "400");
        Assert.True(loginPost.GetProperty("responses").TryGetProperty("401", out _));
        AssertProblemDetailsResponse(loginPost, "401");
        AssertProblemDetailsResponse(loginPost, "429");
        Assert.False(
            loginPost.TryGetProperty("security", out var loginSecurity)
            && loginSecurity.GetArrayLength() > 0);
        Assert.Single(FindHeaderParameters(loginPost, "X-CSRF-TOKEN"));

        var refreshPost = paths.GetProperty("/api/auth/refresh").GetProperty("post");
        Assert.Contains(
            refreshPost.GetProperty("security").EnumerateArray(),
            requirement => requirement.TryGetProperty("RefreshCookie", out _));
        AssertProblemDetailsResponse(refreshPost, "400");
        Assert.Single(FindHeaderParameters(refreshPost, "X-CSRF-TOKEN"));

        var logoutPost = paths.GetProperty("/api/auth/logout").GetProperty("post");
        Assert.False(
            logoutPost.TryGetProperty("security", out var logoutSecurity)
            && logoutSecurity.GetArrayLength() > 0);
        AssertProblemDetailsResponse(logoutPost, "400");
        Assert.Single(FindHeaderParameters(logoutPost, "X-CSRF-TOKEN"));

        var csrfGet = paths.GetProperty("/api/auth/csrf").GetProperty("get");
        Assert.False(
            csrfGet.TryGetProperty("security", out var csrfSecurity)
            && csrfSecurity.GetArrayLength() > 0);
        Assert.Empty(FindHeaderParameters(csrfGet, "X-CSRF-TOKEN"));

        var projectsGet = paths.GetProperty("/api/projects").GetProperty("get");
        Assert.Contains(
            projectsGet.GetProperty("security").EnumerateArray(),
            requirement => requirement.TryGetProperty("Bearer", out _));
    }

    private static void AssertProblemDetailsResponse(JsonElement operation, string statusCode)
    {
        var response = operation.GetProperty("responses").GetProperty(statusCode);
        var content = response.GetProperty("content");
        Assert.True(
            content.TryGetProperty("application/problem+json", out var mediaType),
            $"Expected the {statusCode} response to document 'application/problem+json'. Actual content: {content.GetRawText()}");
        var schema = mediaType.GetProperty("schema");
        Assert.Contains("ProblemDetails", schema.GetRawText(), StringComparison.Ordinal);
    }

    private static void AssertIfMatchHeader(JsonElement operation)
    {
        var parameter = Assert.Single(FindHeaderParameters(operation, "If-Match"));

        Assert.True(parameter.GetProperty("required").GetBoolean());
        Assert.Equal(IfMatchDescription, parameter.GetProperty("description").GetString());
        Assert.Equal("string", parameter.GetProperty("schema").GetProperty("type").GetString());
    }

    private static void AssertETagResponseHeader(JsonElement operation)
    {
        var response = operation.GetProperty("responses").GetProperty("200");
        var headers = response.GetProperty("headers");
        var matchingHeaders = headers.EnumerateObject()
            .Where(header => string.Equals(header.Name, "ETag", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        var header = Assert.Single(matchingHeaders);

        Assert.Equal("string", header.Value.GetProperty("schema").GetProperty("type").GetString());
    }

    private static List<JsonElement> FindHeaderParameters(JsonElement operation, string headerName)
    {
        if (!operation.TryGetProperty("parameters", out var parameters))
        {
            return [];
        }

        return parameters.EnumerateArray()
            .Where(parameter =>
                parameter.TryGetProperty("in", out var location)
                && string.Equals(location.GetString(), "header", StringComparison.OrdinalIgnoreCase)
                && parameter.TryGetProperty("name", out var name)
                && string.Equals(name.GetString(), headerName, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }
}
