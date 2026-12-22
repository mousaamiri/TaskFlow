using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using TaskFlow.API.Contracts;
using TaskFlow.API.Tests.Infrastructure;

namespace TaskFlow.API.Tests;

public sealed class JwtApiTests(JwtApiFactory factory) : IClassFixture<JwtApiFactory>
{
    private static HttpRequestMessage GetMe(string? token = null, string scheme = "Bearer")
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue(scheme, token);
        }

        return request;
    }

    private static async Task<JsonElement> ReadProblemBodyAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("stackTrace", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("exception", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("BEGIN", body, StringComparison.Ordinal);

        using var document = JsonDocument.Parse(body);
        return document.RootElement.Clone();
    }

    private static async Task AssertUnauthorizedChallengeAsync(HttpResponseMessage response, string? forbiddenToken = null)
    {
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.False(response.Headers.Contains("Location"));
        Assert.Contains(
            response.Headers.WwwAuthenticate,
            header => string.Equals(header.Scheme, "Bearer", StringComparison.OrdinalIgnoreCase));

        var problem = await ReadProblemBodyAsync(response);
        Assert.Equal(401, problem.GetProperty("status").GetInt32());
        Assert.Equal("auth.unauthorized", problem.GetProperty("code").GetString());
        if (forbiddenToken is not null)
        {
            Assert.DoesNotContain(forbiddenToken, problem.GetRawText(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Valid_token_returns_the_current_user()
    {
        var userId = Guid.NewGuid();
        using var client = factory.CreateClient();
        using var request = GetMe(JwtTestTokens.CreateValid(userId));

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var me = await response.Content.ReadFromJsonAsync<MeResponse>();
        Assert.NotNull(me);
        Assert.Equal(userId.ToString(), me.UserId);
    }

    [Fact]
    public async Task Missing_token_returns_401_problem_with_bearer_challenge()
    {
        using var client = factory.CreateClient();
        using var request = GetMe();

        using var response = await client.SendAsync(request);

        await AssertUnauthorizedChallengeAsync(response);
    }

    [Fact]
    public async Task Non_bearer_scheme_returns_401_problem()
    {
        using var client = factory.CreateClient();
        var credential = Convert.ToBase64String(Encoding.UTF8.GetBytes("user:pass"));
        using var request = GetMe(credential, "Basic");

        using var response = await client.SendAsync(request);

        await AssertUnauthorizedChallengeAsync(response);
    }

    [Fact]
    public async Task Malformed_token_returns_401_problem()
    {
        using var client = factory.CreateClient();
        using var request = GetMe(JwtTestTokens.Malformed);

        using var response = await client.SendAsync(request);

        await AssertUnauthorizedChallengeAsync(response, JwtTestTokens.Malformed);
    }

    [Fact]
    public async Task Tampered_signature_returns_401_problem()
    {
        var token = JwtTestTokens.CreateTampered(Guid.NewGuid());
        using var client = factory.CreateClient();
        using var request = GetMe(token);

        using var response = await client.SendAsync(request);

        await AssertUnauthorizedChallengeAsync(response, token);
    }

    [Fact]
    public async Task Expired_token_returns_401_problem()
    {
        using var client = factory.CreateClient();
        using var request = GetMe(JwtTestTokens.CreateExpired(Guid.NewGuid()));

        using var response = await client.SendAsync(request);

        await AssertUnauthorizedChallengeAsync(response);
    }

    [Fact]
    public async Task Token_expired_within_clock_skew_is_accepted()
    {
        var now = DateTimeOffset.UtcNow;
        var token = JwtTestTokens.CreateWithExpiration(
            Guid.NewGuid(),
            now.AddHours(-1),
            now.AddSeconds(-15));
        using var client = factory.CreateClient();
        using var request = GetMe(token);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Token_expired_beyond_clock_skew_returns_401_problem()
    {
        var now = DateTimeOffset.UtcNow;
        var token = JwtTestTokens.CreateWithExpiration(
            Guid.NewGuid(),
            now.AddHours(-1),
            now.AddSeconds(-45));
        using var client = factory.CreateClient();
        using var request = GetMe(token);

        using var response = await client.SendAsync(request);

        await AssertUnauthorizedChallengeAsync(response);
    }

    [Fact]
    public async Task Wrong_issuer_returns_401_problem()
    {
        using var client = factory.CreateClient();
        using var request = GetMe(JwtTestTokens.CreateWithIssuer(Guid.NewGuid(), "OtherIssuer"));

        using var response = await client.SendAsync(request);

        await AssertUnauthorizedChallengeAsync(response);
    }

    [Fact]
    public async Task Wrong_audience_returns_401_problem()
    {
        using var client = factory.CreateClient();
        using var request = GetMe(JwtTestTokens.CreateWithAudience(Guid.NewGuid(), "OtherAudience"));

        using var response = await client.SendAsync(request);

        await AssertUnauthorizedChallengeAsync(response);
    }

    [Fact]
    public async Task Token_signed_with_unknown_key_returns_401_problem()
    {
        using var client = factory.CreateClient();
        using var request = GetMe(JwtTestTokens.CreateSignedWithOtherKey(Guid.NewGuid()));

        using var response = await client.SendAsync(request);

        await AssertUnauthorizedChallengeAsync(response);
    }

    [Fact]
    public async Task Hs256_token_returns_401_problem()
    {
        using var client = factory.CreateClient();
        using var request = GetMe(JwtTestTokens.CreateHs256(Guid.NewGuid()));

        using var response = await client.SendAsync(request);

        await AssertUnauthorizedChallengeAsync(response);
    }

    [Fact]
    public async Task Token_without_expiration_returns_401_problem()
    {
        using var client = factory.CreateClient();
        using var request = GetMe(JwtTestTokens.CreateWithoutExpiration(Guid.NewGuid()));

        using var response = await client.SendAsync(request);

        await AssertUnauthorizedChallengeAsync(response);
    }

    [Fact]
    public async Task Token_without_subject_returns_401_problem()
    {
        using var client = factory.CreateClient();
        using var request = GetMe(JwtTestTokens.CreateWithoutSubject());

        using var response = await client.SendAsync(request);

        await AssertUnauthorizedChallengeAsync(response);
    }

    [Fact]
    public async Task Unauthorized_problem_exposes_no_internal_details()
    {
        var token = JwtTestTokens.CreateSignedWithOtherKey(Guid.NewGuid());
        using var client = factory.CreateClient();
        using var request = GetMe(token);

        using var response = await client.SendAsync(request);

        await AssertUnauthorizedChallengeAsync(response, token);
    }

    [Fact]
    public async Task OpenApi_document_is_public_without_a_token()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/openapi/v1.json");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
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
