using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using TaskFlow.API.Contracts;
using TaskFlow.Infrastructure.Identity;

namespace TaskFlow.API.Tests.Infrastructure;

internal sealed record AuthSession(
    string AccessToken,
    string RefreshToken,
    string CsrfToken,
    string CsrfCookie,
    DateTimeOffset RefreshExpiresAtUtc);

/// <summary>
/// Drives the real login / refresh / logout HTTP flow over HTTPS with real cookies and anti-forgery tokens.
/// Every call uses an explicit cookie header or a per-client cookie jar so concurrent requests can present the
/// exact same refresh cookie without a shared jar silently replacing the second input.
/// </summary>
internal static class AuthTestDriver
{
    public const string RefreshCookieName = "__Secure-tf_refresh";
    public const string CsrfCookieName = "__Secure-tf_csrf";

    public static WebApplicationFactory<Program> NewHost(TaskFlowApiFactory factory) =>
        factory.WithWebHostBuilder(_ => { });

    public static HttpClient CreateCookieClient(WebApplicationFactory<Program> host) =>
        host.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = true,
        });

    public static HttpClient CreateStatelessClient(WebApplicationFactory<Program> host) =>
        host.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
        });

    public static async Task<(string Token, string Cookie)> GetCsrfAsync(HttpClient client)
    {
        using var response = await client.GetAsync("/api/auth/csrf");
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<CsrfTokenResponse>();
        Assert.NotNull(body);
        var cookie = ExtractCookie(response, CsrfCookieName);
        Assert.False(
            string.IsNullOrEmpty(cookie),
            $"No CSRF cookie in Set-Cookie: {string.Join(" | ", response.Headers.TryGetValues("Set-Cookie", out var values) ? values : [])}");
        return (body.CsrfToken, cookie);
    }

    public static async Task<AuthSession> LoginAsync(HttpClient client, ApplicationUser user, bool expectTwoFactor = false)
    {
        var (csrfToken, csrfCookie) = await GetCsrfAsync(client);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new { email = user.Email, password = TestUsers.Password }),
        };
        request.Headers.Add("X-CSRF-TOKEN", csrfToken);
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var raw = await response.Content.ReadAsStringAsync();
        using var document = System.Text.Json.JsonDocument.Parse(raw);
        Assert.True(
            document.RootElement.TryGetProperty("status", out var statusElement),
            "The login response is missing the status field.");
        var status = statusElement.GetString();
        string accessToken;
        string? refresh;
        DateTimeOffset expiresAt;
        if (string.Equals(status, "authenticated", StringComparison.Ordinal))
        {
            Assert.False(
                expectTwoFactor,
                "A privileged account must not receive an authenticated session before completing the second factor.");
            accessToken = document.RootElement.GetProperty("accessToken").GetString()!;
            refresh = ExtractCookie(response, RefreshCookieName);
            Assert.True(
                document.RootElement.TryGetProperty("expiresAtUtc", out var expiresElement),
                "The login response is missing expiresAtUtc.");
            expiresAt = expiresElement.GetDateTimeOffset();
        }
        else
        {
            Assert.Equal("requiresTwoFactor", status);
            Assert.False(
                document.RootElement.TryGetProperty("accessToken", out var prematureToken)
                    && prematureToken.ValueKind == System.Text.Json.JsonValueKind.String
                    && !string.IsNullOrEmpty(prematureToken.GetString()),
                "The two-factor challenge response must not carry an access token.");
            Assert.True(
                TestUsers.TryGetAuthenticatorKey(user.Id, out var authenticatorKey),
                "The user has no cached authenticator key; create privileged test users through TestUsers.CreateAsync.");
            var challengeToken = document.RootElement.GetProperty("challengeToken").GetString();
            using var complete = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login/2fa")
            {
                Content = JsonContent.Create(new
                {
                    challengeToken,
                    code = TotpHelper.Compute(authenticatorKey, DateTimeOffset.UtcNow),
                }),
            };
            complete.Headers.Add("X-CSRF-TOKEN", csrfToken);
            using var completed = await client.SendAsync(complete);
            Assert.Equal(HttpStatusCode.OK, completed.StatusCode);
            var body = await completed.Content.ReadFromJsonAsync<LoginResponse>();
            Assert.NotNull(body);
            accessToken = body.AccessToken;
            // The refresh cookie is issued by the response that actually creates the session, which for a
            // two-factor login is the completion response, not the challenge response.
            refresh = ExtractCookie(completed, RefreshCookieName);
            // The access-token expiry also comes from the completion response; the challenge response's
            // expiresAtUtc is the short-lived challenge expiry, not the session's expiry.
            expiresAt = body.ExpiresAtUtc;
        }

        Assert.False(string.IsNullOrEmpty(refresh));
        return new AuthSession(accessToken, refresh, csrfToken, csrfCookie, expiresAt);
    }

    public static HttpRequestMessage RefreshRequest(string refreshCookie, string csrfCookie, string csrfToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        request.Headers.Add("Cookie", $"{RefreshCookieName}={refreshCookie}; {CsrfCookieName}={csrfCookie}");
        request.Headers.Add("X-CSRF-TOKEN", csrfToken);
        return request;
    }

    public static HttpRequestMessage LogoutRequest(string refreshCookie, string csrfCookie, string csrfToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/logout");
        request.Headers.Add("Cookie", $"{RefreshCookieName}={refreshCookie}; {CsrfCookieName}={csrfCookie}");
        request.Headers.Add("X-CSRF-TOKEN", csrfToken);
        return request;
    }

    public static async Task<(HttpStatusCode Status, string? RefreshCookie, string? Json)> SendRefreshAsync(
        WebApplicationFactory<Program> host,
        string refreshCookie,
        string csrfCookie,
        string csrfToken)
    {
        using var client = CreateStatelessClient(host);
        using var request = RefreshRequest(refreshCookie, csrfCookie, csrfToken);
        using var response = await client.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();
        return (response.StatusCode, ExtractCookie(response, RefreshCookieName), body);
    }

    public static string? ExtractCookie(HttpResponseMessage response, string name)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out var values))
        {
            return null;
        }

        foreach (var value in values)
        {
            var first = value.Split(';', 2)[0];
            var separator = first.IndexOf('=');
            if (separator > 0 && first[..separator].Trim() == name)
            {
                return first[(separator + 1)..];
            }
        }

        return null;
    }

    public static string? FindSetCookieHeader(HttpResponseMessage response, string name)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out var values))
        {
            return null;
        }

        return values.FirstOrDefault(value => value.TrimStart().StartsWith(name + "=", StringComparison.Ordinal));
    }
}
