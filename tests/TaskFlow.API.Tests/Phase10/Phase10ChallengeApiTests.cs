using System.Net;
using Microsoft.EntityFrameworkCore;
using TaskFlow.API.Tests.Infrastructure;
using TaskFlow.Application.Rbac;
using TaskFlow.Domain.Identity;

namespace TaskFlow.API.Tests.Phase10;

/// <summary>
/// HTTP-level acceptance tests for the two-step login challenge: password-only accounts still authenticate
/// directly, privileged accounts receive a restricted challenge, and the challenge token is never a bearer token.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class Phase10ChallengeApiTests(TaskFlowApiFactory factory)
{
    [Fact]
    public async Task Password_login_for_a_non_two_factor_user_returns_an_authenticated_session()
    {
        var user = await TestUsers.CreateWithoutTwoFactorAsync(factory);
        using var client = Phase10Api.NewClient(factory);

        var login = await Phase10Api.LoginAsync(client, user.Email!, TestUsers.Password);

        Assert.Equal(HttpStatusCode.OK, login.Status);
        Assert.Equal("authenticated", login.ChallengeStatus);
        Assert.False(string.IsNullOrWhiteSpace(login.AccessToken));
        Assert.False(string.IsNullOrWhiteSpace(login.RefreshCookie));
        Assert.Null(login.ChallengeToken);
    }

    [Fact]
    public async Task Password_login_for_a_privileged_two_factor_user_issues_a_challenge_without_a_session()
    {
        var user = await TestUsers.CreateAsync(factory, RbacCatalog.Admin);
        using var client = Phase10Api.NewClient(factory);

        var login = await Phase10Api.LoginAsync(client, user.Email!, TestUsers.Password);

        Assert.Equal(HttpStatusCode.OK, login.Status);
        Assert.Equal("requiresTwoFactor", login.ChallengeStatus);
        Assert.False(string.IsNullOrWhiteSpace(login.ChallengeToken));
        Assert.Null(login.AccessToken);
        Assert.Null(login.RefreshCookie);
    }

    [Fact]
    public async Task A_challenge_token_is_not_accepted_as_a_bearer_access_token()
    {
        var user = await TestUsers.CreateAsync(factory, RbacCatalog.Admin);
        using var client = Phase10Api.NewClient(factory);
        var login = await Phase10Api.LoginAsync(client, user.Email!, TestUsers.Password);
        Assert.NotNull(login.ChallengeToken);

        using var response = await Phase10Api.GetWithBearerAsync(factory, "/api/me", login.ChallengeToken!);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Completing_a_challenge_with_a_wrong_totp_fails_and_the_correct_code_succeeds()
    {
        var user = await TestUsers.CreateAsync(factory, RbacCatalog.Admin);
        var authenticatorKey = await Phase10Api.AuthenticatorKeyAsync(factory, user.Id);
        Assert.False(string.IsNullOrWhiteSpace(authenticatorKey));
        using var client = Phase10Api.NewClient(factory);
        var (csrfToken, _) = await Phase10Api.CsrfAsync(client);
        var login = await Phase10Api.LoginAsync(client, user.Email!, TestUsers.Password);
        Assert.Equal("requiresTwoFactor", login.ChallengeStatus);
        Assert.NotNull(login.ChallengeToken);

        var wrong = await Phase10Api.CompleteLoginAsync(
            client,
            login.ChallengeToken!,
            TotpHelper.Compute(authenticatorKey!, DateTimeOffset.UtcNow.AddHours(-1)),
            csrfToken);
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.Status);
        Assert.Null(wrong.AccessToken);
        Assert.Null(wrong.RefreshCookie);

        var correct = await Phase10Api.CompleteLoginAsync(
            client,
            login.ChallengeToken!,
            TotpHelper.Compute(authenticatorKey!, DateTimeOffset.UtcNow),
            csrfToken);
        Assert.Equal(HttpStatusCode.OK, correct.Status);
        Assert.False(string.IsNullOrWhiteSpace(correct.AccessToken));
        Assert.False(string.IsNullOrWhiteSpace(correct.RefreshCookie));
    }

    [Fact]
    public async Task Completing_a_challenge_with_an_unknown_token_returns_401()
    {
        using var client = Phase10Api.NewClient(factory);

        var attempt = await Phase10Api.CompleteLoginAsync(client, "unknown-challenge-token", "123456");

        Assert.Equal(HttpStatusCode.Unauthorized, attempt.Status);
        Assert.Null(attempt.AccessToken);
        Assert.Null(attempt.RefreshCookie);
    }

    [Fact]
    public async Task Reusing_a_consumed_login_challenge_returns_401()
    {
        var user = await TestUsers.CreateAsync(factory, RbacCatalog.Admin);
        var authenticatorKey = await Phase10Api.AuthenticatorKeyAsync(factory, user.Id);
        Assert.False(string.IsNullOrWhiteSpace(authenticatorKey));
        using var client = Phase10Api.NewClient(factory);
        var (csrfToken, _) = await Phase10Api.CsrfAsync(client);
        var login = await Phase10Api.LoginAsync(client, user.Email!, TestUsers.Password);
        Assert.NotNull(login.ChallengeToken);
        var code = TotpHelper.Compute(authenticatorKey!, DateTimeOffset.UtcNow);
        var completed = await Phase10Api.CompleteLoginAsync(client, login.ChallengeToken!, code, csrfToken);
        Assert.Equal(HttpStatusCode.OK, completed.Status);

        var reuse = await Phase10Api.CompleteLoginAsync(client, login.ChallengeToken!, code, csrfToken);

        Assert.Equal(HttpStatusCode.Unauthorized, reuse.Status);
        Assert.Null(reuse.AccessToken);
    }

    [Fact]
    public async Task An_accepted_code_cannot_be_replayed_after_a_newer_code_was_accepted()
    {
        var user = await TestUsers.CreateAsync(factory, RbacCatalog.Admin);
        var authenticatorKey = await Phase10Api.AuthenticatorKeyAsync(factory, user.Id);
        Assert.False(string.IsNullOrWhiteSpace(authenticatorKey));

        var settledAt = DateTimeOffset.UtcNow;
        var olderCode = TotpHelper.Compute(authenticatorKey!, settledAt);
        var newerCode = TotpHelper.Compute(authenticatorKey!, settledAt.AddSeconds(30));

        async Task<Phase10Login> CompleteAsync(string code)
        {
            using var client = Phase10Api.NewClient(factory);
            var (csrfToken, _) = await Phase10Api.CsrfAsync(client);
            var login = await Phase10Api.LoginAsync(client, user.Email!, TestUsers.Password);
            Assert.Equal("requiresTwoFactor", login.ChallengeStatus);
            return await Phase10Api.CompleteLoginAsync(client, login.ChallengeToken!, code, csrfToken);
        }

        var first = await CompleteAsync(olderCode);
        Assert.Equal(HttpStatusCode.OK, first.Status);
        var second = await CompleteAsync(newerCode);
        Assert.Equal(HttpStatusCode.OK, second.Status);

        // The authenticator provider would still accept the older code inside its +/-2-step window, but it was
        // already accepted, so replaying it must fail and the fresh challenge must stay open for another code.
        var replay = await CompleteAsync(olderCode);
        Assert.Equal(HttpStatusCode.Unauthorized, replay.Status);
        Assert.Null(replay.AccessToken);
        Assert.Null(replay.RefreshCookie);
        Assert.Equal(1, await Phase10Api.LiveChallengeCountAsync(factory, user.Id));
    }

    [Fact]
    public async Task Exhausting_the_attempt_limit_consumes_the_challenge_permanently()
    {
        var user = await TestUsers.CreateAsync(factory, RbacCatalog.Admin);
        var authenticatorKey = await Phase10Api.AuthenticatorKeyAsync(factory, user.Id);
        Assert.False(string.IsNullOrWhiteSpace(authenticatorKey));
        using var client = Phase10Api.NewClient(factory);
        var (csrfToken, _) = await Phase10Api.CsrfAsync(client);
        var login = await Phase10Api.LoginAsync(client, user.Email!, TestUsers.Password);
        var challenge = login.ChallengeToken!;
        var valid = TotpHelper.Compute(authenticatorKey!, DateTimeOffset.UtcNow);
        var wrong = valid == "000000" ? "111111" : "000000";

        for (var attempt = 0; attempt < TwoFactorChallenge.DefaultMaxAttempts; attempt++)
        {
            var rejected = await Phase10Api.CompleteLoginAsync(client, challenge, wrong, csrfToken);
            Assert.Equal(HttpStatusCode.Unauthorized, rejected.Status);
        }

        var row = await Phase10Api.QueryAsync(factory, db => db.TwoFactorChallenges.AsNoTracking()
            .Where(item => item.UserId == user.Id)
            .OrderBy(item => item.CreatedAtUtc)
            .LastAsync());
        Assert.Equal(TwoFactorChallenge.DefaultMaxAttempts, row.Attempts);
        Assert.NotNull(row.ConsumedAtUtc);

        // The correct code must still be refused because the exhausted challenge is terminal.
        var afterLimit = await Phase10Api.CompleteLoginAsync(client, challenge, valid, csrfToken);
        Assert.Equal(HttpStatusCode.Unauthorized, afterLimit.Status);
        Assert.Null(afterLimit.AccessToken);

        var reread = await Phase10Api.QueryAsync(factory, db => db.TwoFactorChallenges.AsNoTracking()
            .Where(item => item.Id == row.Id)
            .Select(item => item.Attempts)
            .SingleAsync());
        Assert.Equal(TwoFactorChallenge.DefaultMaxAttempts, reread);
    }
}
