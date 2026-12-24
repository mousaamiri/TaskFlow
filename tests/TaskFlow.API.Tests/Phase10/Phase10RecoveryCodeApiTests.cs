using System.Net;
using Microsoft.EntityFrameworkCore;
using TaskFlow.API.Tests.Infrastructure;
using TaskFlow.Application.Audit;
using TaskFlow.Application.Rbac;
using TaskFlow.Domain.Sessions;
using TaskFlow.Infrastructure.Identity;
using TaskFlow.Infrastructure.Security;

namespace TaskFlow.API.Tests.Phase10;

/// <summary>
/// HTTP-level acceptance tests for recovery-code login: a single-use code completes a real challenge,
/// cannot be replayed, an unknown code is rejected, and a recovery login invalidates prior sessions.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class Phase10RecoveryCodeApiTests(TaskFlowApiFactory factory)
{
    private async Task<(ApplicationUser User, string[] RecoveryCodes, string EnrollAccessToken)> EnrollPrivilegedAsync()
    {
        var user = await TestUsers.CreateWithoutTwoFactorAsync(factory, RbacCatalog.Admin);
        var (accessToken, recoveryCodes, _) = await Phase10Api.EnrollAsync(
            factory, user.Email!, TestUsers.Password);
        return (user, recoveryCodes, accessToken);
    }

    [Fact]
    public async Task An_unused_recovery_code_completes_login_and_returns_an_access_token()
    {
        var (user, recoveryCodes, _) = await EnrollPrivilegedAsync();
        using var client = Phase10Api.NewClient(factory);
        var login = await Phase10Api.LoginAsync(client, user.Email!, TestUsers.Password);
        Assert.Equal("requiresTwoFactor", login.ChallengeStatus);
        Assert.NotNull(login.ChallengeToken);

        var completed = await Phase10Api.CompleteLoginAsync(
            client, login.ChallengeToken!, recoveryCodes[0]);

        Assert.Equal(HttpStatusCode.OK, completed.Status);
        Assert.False(string.IsNullOrWhiteSpace(completed.AccessToken));
        Assert.False(string.IsNullOrWhiteSpace(completed.RefreshCookie));
    }

    [Fact]
    public async Task Redeeming_the_same_recovery_code_twice_returns_401()
    {
        var (user, recoveryCodes, _) = await EnrollPrivilegedAsync();
        using var client = Phase10Api.NewClient(factory);
        var firstLogin = await Phase10Api.LoginAsync(client, user.Email!, TestUsers.Password);
        Assert.NotNull(firstLogin.ChallengeToken);
        var first = await Phase10Api.CompleteLoginAsync(client, firstLogin.ChallengeToken!, recoveryCodes[0]);
        Assert.Equal(HttpStatusCode.OK, first.Status);
        var sessionsAfterFirst = await Phase10Api.QueryAsync(factory, db => db.RefreshSessions.AsNoTracking()
            .CountAsync(session => session.UserId == user.Id));

        var secondLogin = await Phase10Api.LoginAsync(client, user.Email!, TestUsers.Password);
        Assert.NotNull(secondLogin.ChallengeToken);
        var second = await Phase10Api.CompleteLoginAsync(client, secondLogin.ChallengeToken!, recoveryCodes[0]);

        Assert.Equal(HttpStatusCode.Unauthorized, second.Status);
        Assert.Null(second.AccessToken);
        Assert.Null(second.RefreshCookie);
        var sessionsAfterSecond = await Phase10Api.QueryAsync(factory, db => db.RefreshSessions.AsNoTracking()
            .CountAsync(session => session.UserId == user.Id));
        Assert.Equal(sessionsAfterFirst, sessionsAfterSecond);
        var audits = await Phase10Api.AuditForAsync(factory, user.Id.ToString());
        Assert.Equal(1, audits.Count(log => log.Action == AuditActions.RecoveryCodeUsed));
        Assert.Contains(audits, log =>
            log.Action == AuditActions.RecoveryCodeRejected && log.Outcome == AuditOutcomes.Failure);
    }

    [Fact]
    public async Task An_unknown_recovery_code_returns_401()
    {
        var (user, _, _) = await EnrollPrivilegedAsync();
        using var client = Phase10Api.NewClient(factory);
        var login = await Phase10Api.LoginAsync(client, user.Email!, TestUsers.Password);
        Assert.NotNull(login.ChallengeToken);

        var attempt = await Phase10Api.CompleteLoginAsync(client, login.ChallengeToken!, "ZZZZ-ZZZZ-ZZZZ");

        Assert.Equal(HttpStatusCode.Unauthorized, attempt.Status);
        Assert.Null(attempt.AccessToken);
    }

    [Fact]
    public async Task Recovery_code_login_advances_access_version_and_invalidates_the_prior_session()
    {
        var (user, recoveryCodes, enrollAccessToken) = await EnrollPrivilegedAsync();
        var versionBefore = await TestUsers.GetAccessVersionAsync(factory, user.Id);
        using var client = Phase10Api.NewClient(factory);
        var login = await Phase10Api.LoginAsync(client, user.Email!, TestUsers.Password);
        Assert.NotNull(login.ChallengeToken);

        var completed = await Phase10Api.CompleteLoginAsync(client, login.ChallengeToken!, recoveryCodes[0]);
        Assert.Equal(HttpStatusCode.OK, completed.Status);

        var versionAfter = await TestUsers.GetAccessVersionAsync(factory, user.Id);
        Assert.True(
            versionAfter > versionBefore,
            $"Expected the access version to advance, before={versionBefore}, after={versionAfter}.");
        using var priorSession = await Phase10Api.GetWithBearerAsync(factory, "/api/me", enrollAccessToken);
        Assert.Equal(HttpStatusCode.Unauthorized, priorSession.StatusCode);
    }

    [Fact]
    public async Task Recovery_code_login_rotates_the_security_stamp()
    {
        var (user, recoveryCodes, _) = await EnrollPrivilegedAsync();
        var stampBefore = await Phase10Api.QueryAsync(factory, db => db.Users.AsNoTracking()
            .Where(candidate => candidate.Id == user.Id)
            .Select(candidate => candidate.SecurityStamp)
            .SingleAsync());
        using var client = Phase10Api.NewClient(factory);
        var login = await Phase10Api.LoginAsync(client, user.Email!, TestUsers.Password);
        Assert.NotNull(login.ChallengeToken);

        var completed = await Phase10Api.CompleteLoginAsync(client, login.ChallengeToken!, recoveryCodes[0]);
        Assert.Equal(HttpStatusCode.OK, completed.Status);

        var stampAfter = await Phase10Api.QueryAsync(factory, db => db.Users.AsNoTracking()
            .Where(candidate => candidate.Id == user.Id)
            .Select(candidate => candidate.SecurityStamp)
            .SingleAsync());
        Assert.NotEqual(stampBefore, stampAfter);
    }

    [Fact]
    public async Task Privileged_session_without_two_factor_verification_is_rejected_by_middleware_and_refresh()
    {
        var user = await TestUsers.CreateAsync(factory, RbacCatalog.Admin);
        var version = await TestUsers.GetAccessVersionAsync(factory, user.Id);
        var sessionId = Guid.NewGuid();
        var tokenId = Guid.NewGuid();
        var rawToken = RefreshTokenHasher.CreateRawToken();
        Assert.True(RefreshTokenHasher.TryHash(rawToken, out var tokenHash));

        await Phase10Api.MutateAsync(factory, async db =>
        {
            var now = DateTimeOffset.UtcNow;
            db.RefreshSessions.Add(RefreshSession.Create(
                sessionId, user.Id, version, now, now.AddDays(14), twoFactorVerifiedAtLogin: false));
            db.RefreshTokens.Add(RefreshToken.Create(
                tokenId, sessionId, user.Id, tokenHash, now, now.AddDays(14)));
            await db.SaveChangesAsync();
        });

        // A password-only privileged session must not pass the freshness middleware even with a validly signed token.
        var accessToken = JwtTestTokens.CreateValid(user.Id, version, sessionId);
        using var meResponse = await Phase10Api.GetWithBearerAsync(factory, "/api/me", accessToken);
        Assert.Equal(HttpStatusCode.Unauthorized, meResponse.StatusCode);

        // Refresh never upgrades a password-only privileged session either.
        using var host = AuthTestDriver.NewHost(factory);
        using var client = AuthTestDriver.CreateCookieClient(host);
        var (csrfToken, csrfCookie) = await AuthTestDriver.GetCsrfAsync(client);
        var (status, refreshedCookie, _) = await AuthTestDriver.SendRefreshAsync(
            host, rawToken, csrfCookie, csrfToken);
        Assert.Equal(HttpStatusCode.Unauthorized, status);
        Assert.True(string.IsNullOrEmpty(refreshedCookie));
    }
}
