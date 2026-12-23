using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using TaskFlow.API.Contracts;
using TaskFlow.API.Tests.Infrastructure;
using TaskFlow.Application.Common.Security;

namespace TaskFlow.API.Tests;

[Collection(SqlCollection.Name)]
public sealed class JwtApiTests(TaskFlowApiFactory factory)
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
        var user = await TestUsers.CreateAsync(factory);
        var accessVersion = await TestUsers.GetAccessVersionAsync(factory, user.Id);
        var sessionId = await TestUsers.CreateSessionAsync(factory, user.Id, accessVersion);
        using var client = factory.CreateClient();
        using var request = GetMe(JwtTestTokens.CreateValid(user.Id, accessVersion, sessionId));

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var me = await response.Content.ReadFromJsonAsync<MeResponse>();
        Assert.NotNull(me);
        Assert.Equal(user.Id, me.UserId);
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
        var user = await TestUsers.CreateAsync(factory);
        var accessVersion = await TestUsers.GetAccessVersionAsync(factory, user.Id);
        var sessionId = await TestUsers.CreateSessionAsync(factory, user.Id, accessVersion);
        var now = DateTimeOffset.UtcNow;
        var token = JwtTestTokens.CreateWithExpiration(
            user.Id,
            now.AddHours(-1),
            now.AddSeconds(-15),
            accessVersion,
            sessionId);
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
    public async Task Token_with_invalid_guid_subject_returns_401_problem()
    {
        using var client = factory.CreateClient();
        using var request = GetMe(JwtTestTokens.CreateWithSubject("not-a-guid"));

        using var response = await client.SendAsync(request);

        await AssertUnauthorizedChallengeAsync(response);
    }

    [Fact]
    public async Task Token_with_empty_guid_subject_returns_401_problem()
    {
        using var client = factory.CreateClient();
        using var request = GetMe(JwtTestTokens.CreateWithSubject(Guid.Empty.ToString()));

        using var response = await client.SendAsync(request);

        await AssertUnauthorizedChallengeAsync(response);
    }

    [Fact]
    public async Task Token_with_duplicate_subject_returns_401_problem()
    {
        using var client = factory.CreateClient();
        using var request = GetMe(JwtTestTokens.CreateWithDuplicateSubject(Guid.NewGuid()));

        using var response = await client.SendAsync(request);

        await AssertUnauthorizedChallengeAsync(response);
    }

    [Fact]
    public async Task Token_with_whitespace_padded_subject_returns_401_problem()
    {
        using var client = factory.CreateClient();
        using var request = GetMe(JwtTestTokens.CreateWithSubject($" {Guid.NewGuid()} "));

        using var response = await client.SendAsync(request);

        await AssertUnauthorizedChallengeAsync(response);
    }

    [Fact]
    public async Task Valid_token_with_approved_and_unapproved_claims_returns_only_approved_identity()
    {
        var user = await TestUsers.CreateAsync(factory);
        var accessVersion = await TestUsers.GetAccessVersionAsync(factory, user.Id);
        var sessionId = await TestUsers.CreateSessionAsync(factory, user.Id, accessVersion);
        var token = JwtTestTokens.CreateWithClaims(user.Id, new Dictionary<string, object>
        {
            ["name"] = "demo-user",
            ["role"] = new[] { "Employee", "Viewer" },
            ["department"] = "Engineering",
            ["organizational_scope"] = "Internal",
            ["email_verified"] = "true",
            ["security_stamp"] = "should-not-leak",
            ["email"] = "user@example.com",
        }, accessVersion, sessionId);
        using var client = factory.CreateClient();
        using var request = GetMe(token);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var me = await response.Content.ReadFromJsonAsync<MeResponse>();
        Assert.NotNull(me);
        Assert.Equal(user.Id, me.UserId);
        Assert.Equal("demo-user", me.UserName);
        Assert.True(me.IsAuthenticated);
        Assert.Equal(["Employee", "Viewer"], me.Roles);
        Assert.Contains(me.Claims, claim => claim.Type == "department" && claim.Value == "Engineering");
        Assert.Contains(me.Claims, claim => claim.Type == "organizational_scope" && claim.Value == "Internal");
        Assert.Contains(me.Claims, claim => claim.Type == "email_verified" && claim.Value == "true");
        Assert.DoesNotContain(me.Claims, claim => claim.Type is "security_stamp" or "email" or "sub" or "role" or "name" or "jti" or "access_version");
    }

    [Fact]
    public async Task Valid_token_without_optional_claims_returns_200()
    {
        var user = await TestUsers.CreateAsync(factory);
        var accessVersion = await TestUsers.GetAccessVersionAsync(factory, user.Id);
        var sessionId = await TestUsers.CreateSessionAsync(factory, user.Id, accessVersion);
        using var client = factory.CreateClient();
        using var request = GetMe(JwtTestTokens.CreateValid(user.Id, accessVersion, sessionId));

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var me = await response.Content.ReadFromJsonAsync<MeResponse>();
        Assert.NotNull(me);
        Assert.Equal(user.Id, me.UserId);
        Assert.Null(me.UserName);
        Assert.True(me.IsAuthenticated);
        Assert.Empty(me.Roles);
        Assert.Empty(me.Claims);
    }

    [Fact]
    public async Task Configured_validation_parameters_build_the_expected_claims_principal()
    {
        var options = factory.Services
            .GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme);
        var userId = Guid.NewGuid();
        var token = JwtTestTokens.CreateWithClaims(userId, new Dictionary<string, object>
        {
            ["name"] = "demo-user",
            ["role"] = new[] { "Employee", "Viewer" },
        });
        var handler = new JsonWebTokenHandler { MapInboundClaims = options.MapInboundClaims };

        var result = await handler.ValidateTokenAsync(token, options.TokenValidationParameters);

        Assert.True(result.IsValid);
        var principal = new ClaimsPrincipal(result.ClaimsIdentity);
        Assert.True(principal.Identity?.IsAuthenticated);
        Assert.Equal("demo-user", principal.Identity!.Name);
        Assert.Equal(userId.ToString(), principal.FindFirst(CustomClaimTypes.Subject)?.Value);
        Assert.Equal(2, principal.FindAll(CustomClaimTypes.Role).Count());
        Assert.True(principal.IsInRole("Employee"));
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
}
