using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using TaskFlow.API.Tests.Infrastructure;

namespace TaskFlow.API.Tests;

/// <summary>
/// Runs against the isolated, database-less host so exhausting the shared login rate-limit partition never
/// affects the SQL-backed tests that share a single host.
/// </summary>
public sealed class RateLimitApiTests(JwtApiFactory factory) : IClassFixture<JwtApiFactory>
{
    private static async Task<JsonElement> ReadProblemBodyAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("stackTrace", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("exception", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("BEGIN", body, StringComparison.Ordinal);

        using var document = JsonDocument.Parse(body);
        return document.RootElement.Clone();
    }

    [Fact]
    public async Task Auth_endpoint_returns_429_problem_when_rate_limit_is_exceeded()
    {
        using var client = factory.CreateClient();
        for (var i = 0; i < 30; i++)
        {
            using var content = JsonContent.Create(new { });
            using var response = await client.PostAsync("/api/auth/login", content);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        using var limitedContent = JsonContent.Create(new { });
        using var limited = await client.PostAsync("/api/auth/login", limitedContent);

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal("application/problem+json", limited.Content.Headers.ContentType?.MediaType);
        var problem = await ReadProblemBodyAsync(limited);
        Assert.Equal(429, problem.GetProperty("status").GetInt32());
        Assert.Equal("rate.limited", problem.GetProperty("code").GetString());
    }
}
