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

    public static async Task<AuthSession> LoginAsync(HttpClient client, ApplicationUser user)
    {
        var (csrfToken, csrfCookie) = await GetCsrfAsync(client);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new { email = user.Email, password = TestUsers.Password }),
        };
        request.Headers.Add("X-CSRF-TOKEN", csrfToken);
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<LoginResponse>();
        Assert.NotNull(body);
        var refresh = ExtractCookie(response, RefreshCookieName);
        Assert.False(string.IsNullOrEmpty(refresh));
        return new AuthSession(body.AccessToken, refresh, csrfToken, csrfCookie, body.ExpiresAtUtc);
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
