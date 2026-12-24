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
            builder.UseSetting("SessionCleanup:Enabled", "false");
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

    [Fact]
    public async Task OpenApi_document_documents_two_factor_and_account_status_paths()
    {
        using var host = CreateHost();
        using var client = host.CreateClient();
        var response = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var paths = document.RootElement.GetProperty("paths");
        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");

        // The login status is true for both login outcomes, so the response is documented as a oneOf that must
        // actually resolve to both registered schemas. A rename would otherwise silently degrade the document.
        var loginPost = paths.GetProperty("/api/auth/login").GetProperty("post");
        var loginSchema = loginPost.GetProperty("responses").GetProperty("200")
            .GetProperty("content").GetProperty("application/json").GetProperty("schema");
        Assert.True(loginSchema.TryGetProperty("oneOf", out var alternatives));
        var loginAlternatives = alternatives.EnumerateArray()
            .Select(item => item.GetProperty("$ref").GetString() ?? string.Empty)
            .ToArray();
        Assert.Contains(loginAlternatives, reference => reference.Contains("LoginResponse", StringComparison.Ordinal));
        Assert.Contains(
            loginAlternatives,
            reference => reference.Contains("TwoFactorChallengeResponse", StringComparison.Ordinal));
        Assert.True(schemas.TryGetProperty("LoginResponse", out _));
        Assert.True(schemas.TryGetProperty("TwoFactorChallengeResponse", out _));

        // Anonymous second-factor endpoints: CSRF-protected POSTs without a bearer requirement.
        var completeLogin = paths.GetProperty("/api/auth/login/2fa").GetProperty("post");
        AssertNoBearerSecurity(completeLogin);
        Assert.Single(FindHeaderParameters(completeLogin, "X-CSRF-TOKEN"));
        AssertResponseSchema(completeLogin, "200", "LoginResponse");
        AssertProblemDetailsResponse(completeLogin, "401");

        var enrollBegin = paths.GetProperty("/api/auth/2fa/enroll/begin").GetProperty("post");
        AssertNoBearerSecurity(enrollBegin);
        Assert.Single(FindHeaderParameters(enrollBegin, "X-CSRF-TOKEN"));
        AssertResponseSchema(enrollBegin, "200", "TwoFactorSetupResponse");
        AssertProblemDetailsResponse(enrollBegin, "401");

        var enrollConfirm = paths.GetProperty("/api/auth/2fa/enroll/confirm").GetProperty("post");
        AssertNoBearerSecurity(enrollConfirm);
        Assert.Single(FindHeaderParameters(enrollConfirm, "X-CSRF-TOKEN"));
        AssertResponseSchema(enrollConfirm, "200", "TwoFactorEnrollmentResponse");

        // Bearer-authenticated second-factor endpoints: the cookie is not used, so no CSRF header is documented.
        var setup = paths.GetProperty("/api/auth/2fa/setup").GetProperty("post");
        AssertBearerSecurity(setup);
        Assert.Empty(FindHeaderParameters(setup, "X-CSRF-TOKEN"));
        AssertResponseSchema(setup, "200", "TwoFactorSetupResponse");
        AssertProblemDetailsResponse(setup, "409");

        var confirm = paths.GetProperty("/api/auth/2fa/confirm").GetProperty("post");
        AssertBearerSecurity(confirm);
        Assert.Empty(FindHeaderParameters(confirm, "X-CSRF-TOKEN"));
        AssertResponseSchema(confirm, "200", "RecoveryCodesResponse");
        AssertProblemDetailsResponse(confirm, "409");

        var regenerate = paths.GetProperty("/api/auth/2fa/recovery-codes/regenerate").GetProperty("post");
        AssertBearerSecurity(regenerate);
        AssertResponseSchema(regenerate, "200", "RecoveryCodesResponse");

        var disable = paths.GetProperty("/api/auth/2fa/disable").GetProperty("post");
        AssertBearerSecurity(disable);
        AssertProblemDetailsResponse(disable, "409");

        var deactivate = paths.GetProperty("/api/admin/users/{userId}/deactivate").GetProperty("post");
        AssertBearerSecurity(deactivate);
        Assert.True(deactivate.GetProperty("responses").TryGetProperty("204", out _));
        AssertProblemDetailsResponse(deactivate, "409");

        var reactivate = paths.GetProperty("/api/admin/users/{userId}/reactivate").GetProperty("post");
        AssertBearerSecurity(reactivate);
        Assert.True(reactivate.GetProperty("responses").TryGetProperty("204", out _));
        AssertProblemDetailsResponse(reactivate, "409");
    }

    private static void AssertResponseSchema(JsonElement operation, string statusCode, string schemaName)
    {
        var mediaType = operation.GetProperty("responses").GetProperty(statusCode)
            .GetProperty("content").GetProperty("application/json");
        var reference = mediaType.GetProperty("schema").GetProperty("$ref").GetString() ?? string.Empty;
        Assert.Contains(schemaName, reference, StringComparison.Ordinal);
    }

    private static void AssertBearerSecurity(JsonElement operation)
    {
        Assert.Contains(
            operation.GetProperty("security").EnumerateArray(),
            requirement => requirement.TryGetProperty("Bearer", out _));
    }

    private static void AssertNoBearerSecurity(JsonElement operation) =>
        Assert.False(
            operation.TryGetProperty("security", out var security) && security.GetArrayLength() > 0);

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
