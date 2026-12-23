using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using TaskFlow.API.Contracts;
using TaskFlow.API.Tests.Infrastructure;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Auth;
using TaskFlow.Domain.Sessions;
using TaskFlow.Infrastructure.Identity;
using TaskFlow.Infrastructure.Persistence;
using TaskFlow.Infrastructure.Security;

namespace TaskFlow.API.Tests;

/// <summary>
/// Exercises the real login / refresh / logout HTTP flow over HTTPS against SQL Server: cookie attributes,
/// rotation, reuse detection, concurrency, logout and session-bound access tokens.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class RefreshSessionApiTests(TaskFlowApiFactory factory)
{
    private const string RefreshCookieName = AuthTestDriver.RefreshCookieName;
    private const string CsrfCookieName = AuthTestDriver.CsrfCookieName;

    [Fact]
    public async Task Login_issues_a_secure_cookie_persists_only_a_digest_and_keeps_two_families_independent()
    {
        var capture = new CapturingLoggerProvider();
        using var host = factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddSingleton<ILoggerProvider>(capture)));
        var user = await TestUsers.CreateAsync(factory);
        using var client = AuthTestDriver.CreateCookieClient(host);
        var (csrfToken, _) = await AuthTestDriver.GetCsrfAsync(client);

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new { email = user.Email, password = TestUsers.Password }),
        };
        request.Headers.Add("X-CSRF-TOKEN", csrfToken);
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadAsStringAsync();
        var login = JsonSerializer.Deserialize<LoginResponse>(body, JsonSerializerOptions.Web)!;
        var refresh = AuthTestDriver.ExtractCookie(response, RefreshCookieName);
        Assert.False(string.IsNullOrEmpty(refresh));

        var setCookie = AuthTestDriver.FindSetCookieHeader(response, RefreshCookieName);
        Assert.NotNull(setCookie);
        var attributes = setCookie!.Split(';').Select(part => part.Trim()).ToArray();
        Assert.Contains(attributes, attribute => attribute.Equals("httponly", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(attributes, attribute => attribute.Equals("secure", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(attributes, attribute => attribute.Equals("samesite=lax", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(attributes, attribute => attribute.Equals("path=/api/auth", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(attributes, attribute => attribute.StartsWith("expires=", StringComparison.OrdinalIgnoreCase));

        // The raw refresh token must never reach the JSON body or the logs.
        Assert.DoesNotContain(refresh!, body, StringComparison.Ordinal);
        Assert.DoesNotContain(capture.Messages, message => message.Contains(refresh!, StringComparison.Ordinal));

        // Only the SHA-256 digest is persisted.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
            var stored = await db.RefreshTokens.AsNoTracking().Where(token => token.UserId == user.Id).ToListAsync();
            var token = Assert.Single(stored);
            Assert.Equal(RefreshToken.HashLength, token.TokenHash.Length);
            Assert.NotEqual(refresh, Convert.ToBase64String(token.TokenHash));
        }

        // A second login creates an independent family.
        using var secondClient = AuthTestDriver.CreateCookieClient(host);
        var second = await AuthTestDriver.LoginAsync(secondClient, user);
        Assert.NotEqual(SidOf(login.AccessToken), SidOf(second.AccessToken));
        Assert.NotEqual(refresh, second.RefreshToken);
    }

    [Fact]
    public async Task Failed_login_creates_no_session()
    {
        using var host = AuthTestDriver.NewHost(factory);
        var user = await TestUsers.CreateAsync(factory);
        using var client = AuthTestDriver.CreateCookieClient(host);
        var (csrfToken, _) = await AuthTestDriver.GetCsrfAsync(client);

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new { email = user.Email, password = "Wrong-Password-123!" }),
        };
        request.Headers.Add("X-CSRF-TOKEN", csrfToken);
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        Assert.False(await db.RefreshSessions.AsNoTracking().AnyAsync(session => session.UserId == user.Id));
    }

    [Fact]
    public async Task Refresh_rotates_the_token_preserving_sid_and_the_absolute_expiry()
    {
        using var host = AuthTestDriver.NewHost(factory);
        var user = await TestUsers.CreateAsync(factory);
        using var client = AuthTestDriver.CreateCookieClient(host);
        var login = await AuthTestDriver.LoginAsync(client, user);
        var sid = SidOf(login.AccessToken);
        var familyExpiry = (await ReadSessionAsync(sid))!.ExpiresAtUtc;

        var (status, successorCookie, json) = await AuthTestDriver.SendRefreshAsync(
            host, login.RefreshToken, login.CsrfCookie, login.CsrfToken);

        Assert.Equal(HttpStatusCode.OK, status);
        var successor = JsonSerializer.Deserialize<LoginResponse>(json!, JsonSerializerOptions.Web)!;
        Assert.Equal(sid, SidOf(successor.AccessToken));
        Assert.NotEqual(login.RefreshToken, successorCookie);
        Assert.Equal(HttpStatusCode.OK, await GetMeAsync(host, successor.AccessToken));

        var session = await ReadSessionAsync(sid);
        Assert.Equal(familyExpiry, session!.ExpiresAtUtc);
        Assert.NotNull(session.LastRotatedAtUtc);

        var tokens = await ReadTokensAsync(sid);
        Assert.Equal(2, tokens.Count);
        var original = tokens.Single(token => token.ReplacedById is not null);
        Assert.NotNull(original.ConsumedAtUtc);
        Assert.Equal(tokens.Single(token => token.ReplacedById is null).Id, original.ReplacedById);
    }

    [Fact]
    public async Task Refresh_rejects_missing_malformed_and_unknown_tokens_and_clears_the_cookie()
    {
        using var host = AuthTestDriver.NewHost(factory);
        var user = await TestUsers.CreateAsync(factory);
        using var client = AuthTestDriver.CreateCookieClient(host);
        var login = await AuthTestDriver.LoginAsync(client, user);

        // Missing refresh cookie.
        using (var stateless = AuthTestDriver.CreateStatelessClient(host))
        using (var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh"))
        {
            request.Headers.Add("Cookie", $"{CsrfCookieName}={login.CsrfCookie}");
            request.Headers.Add("X-CSRF-TOKEN", login.CsrfToken);
            using var response = await stateless.SendAsync(request);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.NotNull(AuthTestDriver.FindSetCookieHeader(response, RefreshCookieName));
        }

        // Malformed refresh cookie.
        var (malformed, _, _) = await AuthTestDriver.SendRefreshAsync(
            host, "not-a-refresh-token", login.CsrfCookie, login.CsrfToken);
        Assert.Equal(HttpStatusCode.Unauthorized, malformed);

        // Unknown but well-formed token.
        var unknown = RefreshTokenHasher.CreateRawToken();
        var (unknownStatus, unknownCookie, _) = await AuthTestDriver.SendRefreshAsync(
            host, unknown, login.CsrfCookie, login.CsrfToken);
        Assert.Equal(HttpStatusCode.Unauthorized, unknownStatus);
        Assert.NotNull(unknownCookie);

        // The real session is untouched by unknown tokens.
        var (validStatus, _, _) = await AuthTestDriver.SendRefreshAsync(
            host, login.RefreshToken, login.CsrfCookie, login.CsrfToken);
        Assert.Equal(HttpStatusCode.OK, validStatus);
    }

    [Fact]
    public async Task Refresh_rejects_expired_session_and_expired_token_at_the_boundary()
    {
        using var host = AuthTestDriver.NewHost(factory);
        var user = await TestUsers.CreateAsync(factory);
        var (csrfToken, csrfCookie) = await GetStatelessCsrfAsync(host);
        var now = DateTimeOffset.UtcNow;

        var expiredSession = await SeedSessionAsync(user.Id, now.AddDays(-1), now, now.AddDays(-1), now.AddDays(5));
        var (sessionStatus, _, _) = await AuthTestDriver.SendRefreshAsync(host, expiredSession, csrfCookie, csrfToken);
        Assert.Equal(HttpStatusCode.Unauthorized, sessionStatus);

        var expiredToken = await SeedSessionAsync(user.Id, now.AddDays(-1), now.AddDays(5), now.AddDays(-1), now);
        var (tokenStatus, _, _) = await AuthTestDriver.SendRefreshAsync(host, expiredToken, csrfCookie, csrfToken);
        Assert.Equal(HttpStatusCode.Unauthorized, tokenStatus);
    }

    [Fact]
    public async Task Refresh_of_an_expired_consumed_token_is_rejected_without_revoking_the_family()
    {
        using var host = AuthTestDriver.NewHost(factory);
        var user = await TestUsers.CreateAsync(factory);
        var (csrfToken, csrfCookie) = await GetStatelessCsrfAsync(host);
        var now = DateTimeOffset.UtcNow;
        var version = await TestUsers.GetAccessVersionAsync(factory, user.Id);
        var sessionId = Guid.NewGuid();
        var expiredRaw = RefreshTokenHasher.CreateRawToken();
        var successorRaw = RefreshTokenHasher.CreateRawToken();
        Assert.True(RefreshTokenHasher.TryHash(expiredRaw, out var expiredHash));
        Assert.True(RefreshTokenHasher.TryHash(successorRaw, out var successorHash));
        var successorId = Guid.NewGuid();

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
            db.RefreshSessions.Add(TaskFlow.Domain.Sessions.RefreshSession.Create(
                sessionId, user.Id, version, now.AddDays(-2), now.AddDays(5)));
            var expired = RefreshToken.Create(
                Guid.NewGuid(), sessionId, user.Id, expiredHash, now.AddDays(-2), now.AddHours(-1));
            expired.MarkConsumed(now.AddDays(-2));
            expired.SetReplacement(successorId);
            db.RefreshTokens.Add(expired);
            db.RefreshTokens.Add(RefreshToken.Create(
                successorId, sessionId, user.Id, successorHash, now.AddDays(-1), now.AddDays(5)));
            await db.SaveChangesAsync();
        }

        var (expiredStatus, _, _) = await AuthTestDriver.SendRefreshAsync(host, expiredRaw, csrfCookie, csrfToken);
        Assert.Equal(HttpStatusCode.Unauthorized, expiredStatus);

        var session = await ReadSessionAsync(sessionId);
        Assert.Null(session!.RevokedAtUtc);

        var (successorStatus, _, _) = await AuthTestDriver.SendRefreshAsync(
            host, successorRaw, csrfCookie, csrfToken);
        Assert.Equal(HttpStatusCode.OK, successorStatus);
    }

    [Fact]
    public async Task Reuse_of_an_older_token_revokes_the_family_and_survives_the_401()
    {
        using var host = AuthTestDriver.NewHost(factory);
        var user = await TestUsers.CreateAsync(factory);
        var other = await TestUsers.CreateAsync(factory);
        using var client = AuthTestDriver.CreateCookieClient(host);
        var a = await AuthTestDriver.LoginAsync(client, user);
        var sid = SidOf(a.AccessToken);

        var (statusB, refreshB, jsonB) = await AuthTestDriver.SendRefreshAsync(
            host, a.RefreshToken, a.CsrfCookie, a.CsrfToken);
        Assert.Equal(HttpStatusCode.OK, statusB);
        var b = JsonSerializer.Deserialize<LoginResponse>(jsonB!, JsonSerializerOptions.Web)!;
        Assert.Equal(sid, SidOf(b.AccessToken));

        var (statusC, refreshC, jsonC) = await AuthTestDriver.SendRefreshAsync(
            host, refreshB!, a.CsrfCookie, a.CsrfToken);
        Assert.Equal(HttpStatusCode.OK, statusC);
        var c = JsonSerializer.Deserialize<LoginResponse>(jsonC!, JsonSerializerOptions.Web)!;

        // Replaying the first token must revoke the whole family before the 401 is returned.
        var (replayStatus, _, _) = await AuthTestDriver.SendRefreshAsync(
            host, a.RefreshToken, a.CsrfCookie, a.CsrfToken);
        Assert.Equal(HttpStatusCode.Unauthorized, replayStatus);

        var session = await ReadSessionAsync(sid);
        Assert.NotNull(session!.RevokedAtUtc);
        Assert.Equal("reuse_detected", session.RevocationReason);
        var tokens = await ReadTokensAsync(sid);
        Assert.All(tokens, token => Assert.NotNull(token.RevokedAtUtc));

        var (successorStatus, _, _) = await AuthTestDriver.SendRefreshAsync(
            host, refreshC!, a.CsrfCookie, a.CsrfToken);
        Assert.Equal(HttpStatusCode.Unauthorized, successorStatus);
        Assert.Equal(HttpStatusCode.Unauthorized, await GetMeAsync(host, c.AccessToken));

        // A separate session of the same user and another user's session both survive.
        using var secondClient = AuthTestDriver.CreateCookieClient(host);
        var separate = await AuthTestDriver.LoginAsync(secondClient, user);
        var (separateStatus, _, _) = await AuthTestDriver.SendRefreshAsync(
            host, separate.RefreshToken, separate.CsrfCookie, separate.CsrfToken);
        Assert.Equal(HttpStatusCode.OK, separateStatus);

        using var otherClient = AuthTestDriver.CreateCookieClient(host);
        var otherSession = await AuthTestDriver.LoginAsync(otherClient, other);
        var (otherStatus, _, _) = await AuthTestDriver.SendRefreshAsync(
            host, otherSession.RefreshToken, otherSession.CsrfCookie, otherSession.CsrfToken);
        Assert.Equal(HttpStatusCode.OK, otherStatus);
    }

    [Fact]
    public async Task Concurrent_refresh_with_the_same_cookie_yields_one_success_and_revokes_the_family()
    {
        using var host = AuthTestDriver.NewHost(factory);
        var user = await TestUsers.CreateAsync(factory);
        using var client = AuthTestDriver.CreateCookieClient(host);
        var login = await AuthTestDriver.LoginAsync(client, user);
        var sid = SidOf(login.AccessToken);

        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<(HttpStatusCode Status, string? Cookie, string? Json)> RunAsync()
        {
            await start.Task;
            return await AuthTestDriver.SendRefreshAsync(
                host, login.RefreshToken, login.CsrfCookie, login.CsrfToken);
        }

        var first = RunAsync();
        var second = RunAsync();
        start.SetResult();
        var results = await Task.WhenAll(first, second);

        Assert.Equal(1, results.Count(result => result.Status == HttpStatusCode.OK));
        Assert.Equal(1, results.Count(result => result.Status == HttpStatusCode.Unauthorized));

        var tokens = await ReadTokensAsync(sid);
        Assert.Equal(2, tokens.Count);
        var session = await ReadSessionAsync(sid);
        Assert.NotNull(session!.RevokedAtUtc);
        Assert.Equal("reuse_detected", session.RevocationReason);

        var winner = results.Single(result => result.Status == HttpStatusCode.OK);
        var winnerLogin = JsonSerializer.Deserialize<LoginResponse>(winner.Json!, JsonSerializerOptions.Web)!;
        Assert.Equal(HttpStatusCode.Unauthorized, await GetMeAsync(host, winnerLogin.AccessToken));
        var (successorStatus, _, _) = await AuthTestDriver.SendRefreshAsync(
            host, winner.Cookie!, login.CsrfCookie, login.CsrfToken);
        Assert.Equal(HttpStatusCode.Unauthorized, successorStatus);
    }

    [Fact]
    public async Task Logout_is_idempotent_and_only_revokes_the_current_session()
    {
        using var host = AuthTestDriver.NewHost(factory);
        var user = await TestUsers.CreateAsync(factory);
        using var client1 = AuthTestDriver.CreateCookieClient(host);
        using var client2 = AuthTestDriver.CreateCookieClient(host);
        var first = await AuthTestDriver.LoginAsync(client1, user);
        var second = await AuthTestDriver.LoginAsync(client2, user);
        Assert.NotEqual(SidOf(first.AccessToken), SidOf(second.AccessToken));

        using (var stateless = AuthTestDriver.CreateStatelessClient(host))
        using (var logout = AuthTestDriver.LogoutRequest(first.RefreshToken, first.CsrfCookie, first.CsrfToken))
        using (var response = await stateless.SendAsync(logout))
        {
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            var cleared = AuthTestDriver.FindSetCookieHeader(response, RefreshCookieName);
            Assert.NotNull(cleared);
            Assert.Contains("expires=thu, 01 jan 1970", cleared!, StringComparison.OrdinalIgnoreCase);
        }

        var (firstStatus, _, _) = await AuthTestDriver.SendRefreshAsync(
            host, first.RefreshToken, first.CsrfCookie, first.CsrfToken);
        Assert.Equal(HttpStatusCode.Unauthorized, firstStatus);
        var (secondStatus, _, _) = await AuthTestDriver.SendRefreshAsync(
            host, second.RefreshToken, second.CsrfCookie, second.CsrfToken);
        Assert.Equal(HttpStatusCode.OK, secondStatus);

        // Repeating logout and logging out without a cookie are both idempotent 204s.
        using (var stateless = AuthTestDriver.CreateStatelessClient(host))
        using (var logout = AuthTestDriver.LogoutRequest(first.RefreshToken, first.CsrfCookie, first.CsrfToken))
        using (var response = await stateless.SendAsync(logout))
        {
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        }

        using (var stateless = AuthTestDriver.CreateStatelessClient(host))
        using (var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/logout"))
        {
            request.Headers.Add("Cookie", $"{CsrfCookieName}={first.CsrfCookie}");
            request.Headers.Add("X-CSRF-TOKEN", first.CsrfToken);
            using var response = await stateless.SendAsync(request);
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        }
    }

    [Fact]
    public async Task Logout_all_revokes_every_session_and_invalidates_access_tokens()
    {
        using var host = AuthTestDriver.NewHost(factory);
        var user = await TestUsers.CreateAsync(factory);
        using var client1 = AuthTestDriver.CreateCookieClient(host);
        using var client2 = AuthTestDriver.CreateCookieClient(host);
        var first = await AuthTestDriver.LoginAsync(client1, user);
        var second = await AuthTestDriver.LoginAsync(client2, user);

        using (var stateless = AuthTestDriver.CreateStatelessClient(host))
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/logout-all");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", first.AccessToken);
            using var response = await stateless.SendAsync(request);
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, await GetMeAsync(host, first.AccessToken));
        var (firstStatus, _, _) = await AuthTestDriver.SendRefreshAsync(
            host, first.RefreshToken, first.CsrfCookie, first.CsrfToken);
        Assert.Equal(HttpStatusCode.Unauthorized, firstStatus);
        var (secondStatus, _, _) = await AuthTestDriver.SendRefreshAsync(
            host, second.RefreshToken, second.CsrfCookie, second.CsrfToken);
        Assert.Equal(HttpStatusCode.Unauthorized, secondStatus);
    }

    [Fact]
    public async Task Deactivation_revokes_sessions_and_reactivation_does_not_revive_them()
    {
        using var host = AuthTestDriver.NewHost(factory);
        var user = await TestUsers.CreateAsync(factory);
        using var client = AuthTestDriver.CreateCookieClient(host);
        var session = await AuthTestDriver.LoginAsync(client, user);

        using (var scope = factory.Services.CreateScope())
        {
            var status = scope.ServiceProvider.GetRequiredService<IAccountStatusService>();
            Assert.True((await status.SetActiveAsync(user.Id, false, CancellationToken.None)).IsSuccess);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, await GetMeAsync(host, session.AccessToken));
        var (afterDeactivate, _, _) = await AuthTestDriver.SendRefreshAsync(
            host, session.RefreshToken, session.CsrfCookie, session.CsrfToken);
        Assert.Equal(HttpStatusCode.Unauthorized, afterDeactivate);

        using (var scope = factory.Services.CreateScope())
        {
            var status = scope.ServiceProvider.GetRequiredService<IAccountStatusService>();
            Assert.True((await status.SetActiveAsync(user.Id, true, CancellationToken.None)).IsSuccess);
        }

        var (afterReactivate, _, _) = await AuthTestDriver.SendRefreshAsync(
            host, session.RefreshToken, session.CsrfCookie, session.CsrfToken);
        Assert.Equal(HttpStatusCode.Unauthorized, afterReactivate);
        Assert.Equal(HttpStatusCode.Unauthorized, await GetMeAsync(host, session.AccessToken));
    }

    [Fact]
    public async Task Password_reset_revokes_sessions()
    {
        using var host = AuthTestDriver.NewHost(factory);
        var user = await TestUsers.CreateAsync(factory);
        using var client = AuthTestDriver.CreateCookieClient(host);
        var session = await AuthTestDriver.LoginAsync(client, user);

        string resetToken;
        using (var scope = factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var entity = await users.FindByIdAsync(user.Id.ToString());
            resetToken = await users.GeneratePasswordResetTokenAsync(entity!);
        }

        using (var scope = factory.Services.CreateScope())
        {
            var accounts = scope.ServiceProvider.GetRequiredService<IAccountService>();
            var result = await accounts.ResetAsync(
                new ResetPassword
                {
                    Email = user.Email!,
                    Token = resetToken,
                    NewPassword = "New-Password-123!",
                },
                CancellationToken.None);
            Assert.True(result.IsSuccess);
        }

        var (status, _, _) = await AuthTestDriver.SendRefreshAsync(
            host, session.RefreshToken, session.CsrfCookie, session.CsrfToken);
        Assert.Equal(HttpStatusCode.Unauthorized, status);
        Assert.Equal(HttpStatusCode.Unauthorized, await GetMeAsync(host, session.AccessToken));
    }

    [Fact]
    public async Task Access_tokens_require_a_live_session_bound_to_the_same_user()
    {
        using var host = AuthTestDriver.NewHost(factory);
        var user = await TestUsers.CreateAsync(factory);
        var other = await TestUsers.CreateAsync(factory);
        var version = await TestUsers.GetAccessVersionAsync(factory, user.Id);

        var sid = await TestUsers.CreateSessionAsync(factory, user.Id, version);
        Assert.Equal(HttpStatusCode.OK, await GetMeAsync(host, JwtTestTokens.CreateValid(user.Id, version, sid)));

        Assert.Equal(HttpStatusCode.Unauthorized, await GetMeAsync(host, JwtTestTokens.CreateWithoutSessionId(user.Id)));
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            await GetMeAsync(host, JwtTestTokens.CreateValid(user.Id, version, Guid.NewGuid())));

        var otherVersion = await TestUsers.GetAccessVersionAsync(factory, other.Id);
        var otherSid = await TestUsers.CreateSessionAsync(factory, other.Id, otherVersion);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            await GetMeAsync(host, JwtTestTokens.CreateValid(user.Id, version, otherSid)));

        using var client = AuthTestDriver.CreateCookieClient(host);
        var session = await AuthTestDriver.LoginAsync(client, user);
        Assert.Equal(HttpStatusCode.OK, await GetMeAsync(host, session.AccessToken));
        using (var stateless = AuthTestDriver.CreateStatelessClient(host))
        using (var logout = AuthTestDriver.LogoutRequest(session.RefreshToken, session.CsrfCookie, session.CsrfToken))
        using (var response = await stateless.SendAsync(logout))
        {
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, await GetMeAsync(host, session.AccessToken));
    }

    private static Guid SidOf(string accessToken) =>
        Guid.Parse(new JsonWebTokenHandler().ReadJsonWebToken(accessToken).GetClaim("sid").Value);

    private static async Task<HttpStatusCode> GetMeAsync(WebApplicationFactory<Program> host, string? accessToken)
    {
        using var client = AuthTestDriver.CreateStatelessClient(host);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        if (accessToken is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        }

        using var response = await client.SendAsync(request);
        return response.StatusCode;
    }

    private static async Task<(string Token, string Cookie)> GetStatelessCsrfAsync(WebApplicationFactory<Program> host)
    {
        using var client = AuthTestDriver.CreateStatelessClient(host);
        return await AuthTestDriver.GetCsrfAsync(client);
    }

    private async Task<TaskFlow.Domain.Sessions.RefreshSession?> ReadSessionAsync(Guid sessionId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        return await db.RefreshSessions.AsNoTracking().SingleOrDefaultAsync(session => session.Id == sessionId);
    }

    private async Task<List<RefreshToken>> ReadTokensAsync(Guid sessionId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        return await db.RefreshTokens.AsNoTracking().Where(token => token.SessionId == sessionId).ToListAsync();
    }

    private async Task<string> SeedSessionAsync(
        Guid userId,
        DateTimeOffset sessionCreatedAt,
        DateTimeOffset sessionExpiresAt,
        DateTimeOffset tokenCreatedAt,
        DateTimeOffset tokenExpiresAt)
    {
        var raw = RefreshTokenHasher.CreateRawToken();
        Assert.True(RefreshTokenHasher.TryHash(raw, out var hash));
        var version = await TestUsers.GetAccessVersionAsync(factory, userId);
        var sessionId = Guid.NewGuid();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        db.RefreshSessions.Add(TaskFlow.Domain.Sessions.RefreshSession.Create(
            sessionId, userId, version, sessionCreatedAt, sessionExpiresAt));
        db.RefreshTokens.Add(RefreshToken.Create(
            Guid.NewGuid(), sessionId, userId, hash, tokenCreatedAt, tokenExpiresAt));
        await db.SaveChangesAsync();
        return raw;
    }

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public ConcurrentQueue<string> Messages { get; } = new();

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(Messages);

        public void Dispose()
        {
        }

        private sealed class CapturingLogger(ConcurrentQueue<string> messages) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                messages.Enqueue(formatter(state, exception) + (exception?.ToString() ?? string.Empty));
            }
        }
    }
}
