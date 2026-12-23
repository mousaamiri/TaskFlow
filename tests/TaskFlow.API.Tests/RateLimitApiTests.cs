using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using TaskFlow.API.Contracts;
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
        using var csrfResponse = await client.GetAsync("/api/auth/csrf");
        csrfResponse.EnsureSuccessStatusCode();
        var csrf = await csrfResponse.Content.ReadFromJsonAsync<CsrfTokenResponse>();
        Assert.NotNull(csrf);

        // The CSRF GET consumed one of the 30 permits for this IP partition, so 29 more requests pass validation
        // (400 from the empty login body) and the next one is rejected by the limiter.
        for (var i = 0; i < 29; i++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
            {
                Content = JsonContent.Create(new { }),
            };
            request.Headers.Add("X-CSRF-TOKEN", csrf.CsrfToken);
            using var response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        }

        using var limitedRequest = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new { }),
        };
        limitedRequest.Headers.Add("X-CSRF-TOKEN", csrf.CsrfToken);
        using var limited = await client.SendAsync(limitedRequest);

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal("application/problem+json", limited.Content.Headers.ContentType?.MediaType);
        var problem = await ReadProblemBodyAsync(limited);
        Assert.Equal(429, problem.GetProperty("status").GetInt32());
        Assert.Equal("rate.limited", problem.GetProperty("code").GetString());
    }
}
