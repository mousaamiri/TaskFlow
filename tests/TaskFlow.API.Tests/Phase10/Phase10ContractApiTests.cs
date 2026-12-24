using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using TaskFlow.API.Contracts;
using TaskFlow.API.Tests.Infrastructure;

namespace TaskFlow.API.Tests.Phase10;

/// <summary>
/// HTTP-level contract tests for the Phase 10 authentication surface: anti-forgery enforcement, the CSRF
/// bootstrap endpoint, the bearer challenge on protected endpoints and stable problem codes.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class Phase10ContractApiTests(TaskFlowApiFactory factory)
{
    [Fact]
    public async Task Login_without_csrf_header_returns_400_antiforgery_problem()
    {
        using var client = Phase10Api.NewClient(factory, handleCookies: false);

        using var response = await Phase10Api.PostJsonAsync(
            client,
            "/api/auth/login",
            new { email = "nobody@example.com", password = "whatever" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(body);
        Assert.True(document.RootElement.TryGetProperty("code", out var code), body);
        Assert.Equal("auth.csrf_invalid", code.GetString());
    }

    [Fact]
    public async Task Csrf_endpoint_returns_a_token_and_is_no_store()
    {
        using var client = Phase10Api.NewClient(factory);

        using var response = await client.GetAsync("/api/auth/csrf");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.False(string.IsNullOrEmpty(AuthTestDriver.ExtractCookie(response, AuthTestDriver.CsrfCookieName)));
        var body = await response.Content.ReadFromJsonAsync<CsrfTokenResponse>();
        Assert.NotNull(body);
        Assert.False(string.IsNullOrWhiteSpace(body.CsrfToken));
    }

    [Fact]
    public async Task Anonymous_two_factor_setup_returns_401_with_a_bearer_challenge()
    {
        using var client = Phase10Api.NewClient(factory);
        var (csrfToken, _) = await Phase10Api.CsrfAsync(client);

        using var response = await Phase10Api.PostJsonAsync(
            client,
            "/api/auth/2fa/setup",
            new { password = "whatever" },
            csrfToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains(response.Headers.WwwAuthenticate, header => header.Scheme == "Bearer");
    }

    [Fact]
    public async Task A_failed_login_returns_a_stable_problem_code_and_never_echoes_a_refresh_token()
    {
        using var client = Phase10Api.NewClient(factory);
        var (csrfToken, _) = await Phase10Api.CsrfAsync(client);

        using var response = await Phase10Api.PostJsonAsync(
            client,
            "/api/auth/login",
            new { email = "nobody@example.com", password = "wrong-password" },
            csrfToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(body);
        Assert.True(document.RootElement.TryGetProperty("code", out var code), body);
        Assert.Equal("auth.denied", code.GetString());
        Assert.DoesNotContain("refreshToken", body, StringComparison.OrdinalIgnoreCase);
        Assert.Null(AuthTestDriver.ExtractCookie(response, AuthTestDriver.RefreshCookieName));
    }
}
