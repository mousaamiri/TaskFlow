using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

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

    [Fact]
    public async Task OpenApi_document_documents_project_concurrency_headers()
    {
        using var host = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("Database:MigrateOnStartup", "false");
            builder.UseSetting("ConnectionStrings:TaskFlow", "Server=localhost;Database=OpenApiOnly;Integrated Security=True;TrustServerCertificate=True");
        });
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
