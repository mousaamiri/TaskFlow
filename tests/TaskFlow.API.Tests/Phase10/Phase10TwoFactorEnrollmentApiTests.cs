using System.Net;
using Microsoft.EntityFrameworkCore;
using TaskFlow.API.Tests.Infrastructure;
using TaskFlow.Application.Audit;
using TaskFlow.Application.Rbac;

namespace TaskFlow.API.Tests.Phase10;

/// <summary>
/// HTTP-level acceptance tests for the restricted enrollment flow: a privileged account with no second
/// factor completes enrollment through the real challenge, authenticator key and TOTP verification path.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class Phase10TwoFactorEnrollmentApiTests(TaskFlowApiFactory factory)
{
    private static string WrongTotp(string sharedKey) =>
        TotpHelper.Compute(sharedKey, DateTimeOffset.UtcNow.AddHours(-1));

    [Fact]
    public async Task Confirm_enrollment_with_wrong_totp_returns_401_and_keeps_two_factor_disabled()
    {
        var user = await TestUsers.CreateWithoutTwoFactorAsync(factory, RbacCatalog.Admin);
        using var client = Phase10Api.NewClient(factory);
        var (csrfToken, _) = await Phase10Api.CsrfAsync(client);
        var login = await Phase10Api.LoginAsync(client, user.Email!, TestUsers.Password);
        Assert.Equal(HttpStatusCode.OK, login.Status);
        Assert.Equal("requiresEnrollment", login.ChallengeStatus);
        Assert.NotNull(login.ChallengeToken);
        var setup = await Phase10Api.BeginEnrollmentAsync(client, login.ChallengeToken!, csrfToken);

        using var response = await Phase10Api.PostJsonAsync(
            client,
            "/api/auth/2fa/enroll/confirm",
            new { challengeToken = login.ChallengeToken, code = WrongTotp(setup.SharedKey) },
            csrfToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("accessToken", body, StringComparison.OrdinalIgnoreCase);
        Assert.Null(AuthTestDriver.ExtractCookie(response, AuthTestDriver.RefreshCookieName));
        Assert.False(await Phase10Api.TwoFactorEnabledAsync(factory, user.Id));
    }

    [Fact]
    public async Task Confirm_enrollment_with_correct_totp_issues_session_recovery_codes_and_audit()
    {
        var user = await TestUsers.CreateWithoutTwoFactorAsync(factory, RbacCatalog.Admin);

        var (accessToken, recoveryCodes, _) = await Phase10Api.EnrollAsync(
            factory, user.Email!, TestUsers.Password);

        Assert.False(string.IsNullOrWhiteSpace(accessToken));
        Assert.NotEmpty(recoveryCodes);
        Assert.True(await Phase10Api.TwoFactorEnabledAsync(factory, user.Id));
        var logs = await Phase10Api.QueryAsync(factory, db => db.AuditLogs.AsNoTracking()
            .Where(log => log.Action == AuditActions.TwoFactorEnabled
                && (log.ActorId == user.Id || log.ResourceId == user.Id.ToString()))
            .ToListAsync());
        Assert.Contains(logs, log =>
            log.Outcome == AuditOutcomes.Success
            && log.ResourceType == AuditResourceTypes.User);
    }

    [Fact]
    public async Task Enroll_begin_with_garbage_challenge_token_returns_401()
    {
        using var client = Phase10Api.NewClient(factory);
        var (csrfToken, _) = await Phase10Api.CsrfAsync(client);

        using var response = await Phase10Api.PostJsonAsync(
            client,
            "/api/auth/2fa/enroll/begin",
            new { challengeToken = "not-a-real-challenge" },
            csrfToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Reusing_a_consumed_enrollment_challenge_returns_401()
    {
        var user = await TestUsers.CreateWithoutTwoFactorAsync(factory, RbacCatalog.Admin);
        using var client = Phase10Api.NewClient(factory);
        var (csrfToken, _) = await Phase10Api.CsrfAsync(client);
        var login = await Phase10Api.LoginAsync(client, user.Email!, TestUsers.Password);
        Assert.Equal("requiresEnrollment", login.ChallengeStatus);
        Assert.NotNull(login.ChallengeToken);
        var setup = await Phase10Api.BeginEnrollmentAsync(client, login.ChallengeToken!, csrfToken);
        var code = TotpHelper.Compute(setup.SharedKey, DateTimeOffset.UtcNow);
        var completed = await Phase10Api.ConfirmEnrollmentAsync(client, login.ChallengeToken!, code, csrfToken);
        Assert.False(string.IsNullOrWhiteSpace(completed.AccessToken));

        using var reuse = await Phase10Api.PostJsonAsync(
            client,
            "/api/auth/2fa/enroll/confirm",
            new { challengeToken = login.ChallengeToken, code },
            csrfToken);

        Assert.Equal(HttpStatusCode.Unauthorized, reuse.StatusCode);
    }
}
