using System.Buffers.Text;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow.API.Contracts;
using TaskFlow.API.Tests.Infrastructure;
using TaskFlow.Application.Audit;
using TaskFlow.Domain.Audit;
using TaskFlow.Domain.Identity;
using TaskFlow.Infrastructure.Identity;
using TaskFlow.Infrastructure.Persistence;
using TaskFlow.Infrastructure.Security;

namespace TaskFlow.API.Tests.Phase10;

internal sealed record Phase10Login(
    HttpStatusCode Status,
    string? AccessToken,
    string? RefreshCookie,
    string? ChallengeStatus,
    string? ChallengeToken,
    string? Body);

/// <summary>
/// Drives the Phase 10 identity flows over the real HTTPS pipeline with real cookies, anti-forgery tokens,
/// real JWT validation and real SQL Server persistence. No authentication bypass is used.
/// </summary>
internal static class Phase10Api
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static HttpClient NewClient(WebApplicationFactory<Program> host, bool handleCookies = true) =>
        host.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = handleCookies,
        });

    public static async Task<(string Token, string Cookie)> CsrfAsync(HttpClient client)
    {
        using var response = await client.GetAsync("/api/auth/csrf");
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<CsrfTokenResponse>();
        Assert.NotNull(body);
        // An antiforgery cookie is issued when a client first bootstraps; a repeat bootstrap on a client that
        // already holds a valid cookie token does not rewrite the Set-Cookie header, so the cookie may be absent
        // here. The cookie contract itself is asserted by the dedicated CSRF contract test on a fresh client.
        var cookie = AuthTestDriver.ExtractCookie(response, AuthTestDriver.CsrfCookieName) ?? string.Empty;
        return (body.CsrfToken, cookie);
    }

    public static async Task<HttpResponseMessage> PostJsonAsync(
        HttpClient client,
        string path,
        object body,
        string? csrfToken = null,
        string? bearer = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = JsonContent.Create(body),
        };
        if (csrfToken is not null)
        {
            request.Headers.Add("X-CSRF-TOKEN", csrfToken);
        }

        if (bearer is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        }

        return await client.SendAsync(request);
    }

    public static async Task<Phase10Login> LoginAsync(HttpClient client, string email, string password)
    {
        var (csrfToken, _) = await CsrfAsync(client);
        using var response = await PostJsonAsync(client, "/api/auth/login", new { email, password }, csrfToken);
        return await ReadLoginAsync(response);
    }

    public static async Task<Phase10Login> CompleteLoginAsync(
        HttpClient client,
        string challengeToken,
        string code,
        string? csrfToken = null)
    {
        var token = csrfToken ?? (await CsrfAsync(client)).Token;
        using var response = await PostJsonAsync(
            client,
            "/api/auth/login/2fa",
            new { challengeToken, code },
            token);
        return await ReadLoginAsync(response);
    }

    private static async Task<Phase10Login> ReadLoginAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        string? accessToken = null;
        string? challengeStatus = null;
        string? challengeToken = null;
        if (!string.IsNullOrWhiteSpace(body))
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.TryGetProperty("accessToken", out var access) && access.ValueKind == JsonValueKind.String)
            {
                accessToken = access.GetString();
            }

            if (document.RootElement.TryGetProperty("status", out var status) && status.ValueKind == JsonValueKind.String)
            {
                challengeStatus = status.GetString();
            }

            if (document.RootElement.TryGetProperty("challengeToken", out var challenge) && challenge.ValueKind == JsonValueKind.String)
            {
                challengeToken = challenge.GetString();
            }
        }

        return new Phase10Login(
            response.StatusCode,
            accessToken,
            AuthTestDriver.ExtractCookie(response, AuthTestDriver.RefreshCookieName),
            challengeStatus,
            challengeToken,
            body);
    }

    public static async Task<TwoFactorSetupResponse> BeginEnrollmentAsync(
        HttpClient client,
        string challengeToken,
        string csrfToken,
        string? recoveryAuthorization = null)
    {
        using var response = await PostJsonAsync(
            client,
            "/api/auth/2fa/enroll/begin",
            new { challengeToken, recoveryAuthorization },
            csrfToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var setup = await response.Content.ReadFromJsonAsync<TwoFactorSetupResponse>(Json);
        Assert.NotNull(setup);
        return setup;
    }

    public static async Task<TwoFactorEnrollmentResponse> ConfirmEnrollmentAsync(
        HttpClient client,
        string challengeToken,
        string code,
        string csrfToken)
    {
        using var response = await PostJsonAsync(
            client,
            "/api/auth/2fa/enroll/confirm",
            new { challengeToken, code },
            csrfToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var completed = await response.Content.ReadFromJsonAsync<TwoFactorEnrollmentResponse>(Json);
        Assert.NotNull(completed);
        return completed;
    }

    /// <summary>
    /// Runs the full real enrollment flow for a privileged account that has no second factor yet: password
    /// login, restricted enrollment challenge, authenticator key, TOTP confirmation and session issuance.
    /// </summary>
    public static async Task<(string AccessToken, string[] RecoveryCodes, string AuthenticatorKey)> EnrollAsync(
        WebApplicationFactory<Program> host,
        string email,
        string password)
    {
        using var client = NewClient(host);
        var (csrfToken, _) = await CsrfAsync(client);
        var login = await LoginAsync(client, email, password);
        Assert.Equal(HttpStatusCode.OK, login.Status);
        Assert.Equal("requiresEnrollment", login.ChallengeStatus);
        Assert.NotNull(login.ChallengeToken);
        var setup = await BeginEnrollmentAsync(client, login.ChallengeToken!, csrfToken);
        var code = TotpHelper.Compute(setup.SharedKey, DateTimeOffset.UtcNow);
        var completed = await ConfirmEnrollmentAsync(client, login.ChallengeToken!, code, csrfToken);
        return (completed.AccessToken, completed.RecoveryCodes.ToArray(), setup.SharedKey);
    }

    public static async Task<string> LoginWithTotpAsync(
        HttpClient client,
        string email,
        string password,
        string authenticatorKey)
    {
        var (csrfToken, _) = await CsrfAsync(client);
        var login = await LoginAsync(client, email, password);
        Assert.Equal(HttpStatusCode.OK, login.Status);
        Assert.Equal("requiresTwoFactor", login.ChallengeStatus);
        Assert.NotNull(login.ChallengeToken);
        var completed = await CompleteLoginAsync(
            client,
            login.ChallengeToken!,
            TotpHelper.Compute(authenticatorKey, DateTimeOffset.UtcNow),
            csrfToken);
        Assert.Equal(HttpStatusCode.OK, completed.Status);
        Assert.NotNull(completed.AccessToken);
        return completed.AccessToken!;
    }

    public static async Task<T> QueryAsync<T>(
        WebApplicationFactory<Program> host,
        Func<TaskFlowDbContext, Task<T>> query)
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        return await query(db);
    }

    /// <summary>
    /// Persists a mutation through a real request-scoped <see cref="TaskFlowDbContext"/>.
    /// </summary>
    public static async Task MutateAsync(
        WebApplicationFactory<Program> host,
        Func<TaskFlowDbContext, Task> mutate)
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        await mutate(db);
    }

    /// <summary>
    /// Inserts a genuinely live login challenge straight into the challenge store and returns its raw token.
    /// Password login deliberately consumes any earlier open challenge for the same user and purpose, so two
    /// live challenges can never be produced through the login endpoint; concurrency and replay tests seed the
    /// second one here with a token the test can present.
    /// </summary>
    public static async Task<string> SeedLiveLoginChallengeAsync(
        WebApplicationFactory<Program> host,
        Guid userId)
    {
        var bytes = RandomNumberGenerator.GetBytes(RefreshTokenHasher.TokenByteLength);
        var rawToken = Base64Url.EncodeToString(bytes);
        var tokenHash = SHA256.HashData(bytes);

        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        var state = await db.Users.AsNoTracking()
            .Where(user => user.Id == userId)
            .Select(user => new { user.AccessVersion, user.SecurityStamp })
            .SingleAsync();
        var now = DateTimeOffset.UtcNow;
        db.TwoFactorChallenges.Add(TwoFactorChallenge.Create(
            Guid.NewGuid(),
            userId,
            TwoFactorChallenge.LoginPurpose,
            tokenHash,
            now,
            now.AddMinutes(5),
            TwoFactorChallenge.DefaultMaxAttempts,
            state.AccessVersion,
            state.SecurityStamp ?? string.Empty));
        await db.SaveChangesAsync();
        return rawToken;
    }

    public static Task<int> LiveChallengeCountAsync(WebApplicationFactory<Program> host, Guid userId) =>
        QueryAsync(host, db => db.TwoFactorChallenges.AsNoTracking()
            .CountAsync(challenge => challenge.UserId == userId && challenge.ConsumedAtUtc == null));

    public static Task<List<AuditLog>> AuditForAsync(WebApplicationFactory<Program> host, string resourceId) =>
        QueryAsync(host, db => db.AuditLogs.AsNoTracking()
            .Where(log => log.ResourceId == resourceId)
            .OrderBy(log => log.Id)
            .ToListAsync());

    public static async Task<string?> AuthenticatorKeyAsync(WebApplicationFactory<Program> host, Guid userId)
    {
        using var scope = host.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await users.FindByIdAsync(userId.ToString());
        return user is null ? null : await users.GetAuthenticatorKeyAsync(user);
    }

    public static async Task<bool> TwoFactorEnabledAsync(WebApplicationFactory<Program> host, Guid userId)
    {
        using var scope = host.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await users.FindByIdAsync(userId.ToString());
        return user?.TwoFactorEnabled ?? false;
    }

    public static async Task<HttpResponseMessage> GetWithBearerAsync(
        WebApplicationFactory<Program> host,
        string path,
        string accessToken)
    {
        using var client = NewClient(host, handleCookies: false);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return await client.GetAsync(path);
    }

    /// <summary>Reads the stable <c>code</c> extension from an RFC 7807 problem response.</summary>
    public static async Task<string?> ProblemCodeAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        using var document = JsonDocument.Parse(body);
        return document.RootElement.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.String
            ? code.GetString()
            : null;
    }

    /// <summary>Releases a fixed number of coordinated tasks at once so the requests truly overlap.</summary>
    public sealed class ReleaseGate(int participants)
    {
        private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _remaining = participants;

        public Task WaitAsync()
        {
            if (Interlocked.Decrement(ref _remaining) == 0)
            {
                _closed.TrySetResult();
            }

            return _closed.Task;
        }
    }
}
