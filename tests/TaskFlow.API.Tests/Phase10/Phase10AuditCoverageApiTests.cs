using System.Net;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using TaskFlow.API.Tests.Infrastructure;
using TaskFlow.Application.Audit;
using TaskFlow.Application.Rbac;
using TaskFlow.Infrastructure.Identity;

namespace TaskFlow.API.Tests.Phase10;

/// <summary>
/// Proves the audit and lockout coverage the acceptance suites do not assert: a completed second-factor login is
/// recorded as a successful login, refused logins are recorded (with no fabricated actor for an unknown account),
/// and a failed re-authentication keeps the Identity lockout counter instead of discarding it with the rollback
/// of the privileged operation.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class Phase10AuditCoverageApiTests(TaskFlowApiFactory factory)
{
    [Fact]
    public async Task A_two_factor_login_records_a_successful_login_audit()
    {
        var admin = await TestUsers.CreateAsync(factory, RbacCatalog.Admin);
        var key = await Phase10Api.AuthenticatorKeyAsync(factory, admin.Id);
        Assert.False(string.IsNullOrWhiteSpace(key));
        using var client = Phase10Api.NewClient(factory);

        var bearer = await Phase10Api.LoginWithTotpAsync(client, admin.Email!, TestUsers.Password, key!);
        Assert.False(string.IsNullOrWhiteSpace(bearer));

        var audits = await Phase10Api.AuditForAsync(factory, admin.Id.ToString());
        Assert.Contains(audits, log =>
            log.Action == AuditActions.LoginSucceeded
            && log.Outcome == AuditOutcomes.Success
            && log.ActorId == admin.Id);
        Assert.Contains(audits, log => log.Action == AuditActions.TwoFactorChallengeCompleted);
    }

    [Fact]
    public async Task A_recovery_code_login_records_a_success_and_the_recovery_code_use()
    {
        var admin = await TestUsers.CreateAsync(factory, RbacCatalog.Admin);
        var recoveryCodes = await GenerateRecoveryCodesAsync(admin);
        using var client = Phase10Api.NewClient(factory);
        var (csrfToken, _) = await Phase10Api.CsrfAsync(client);

        var login = await Phase10Api.LoginAsync(client, admin.Email!, TestUsers.Password);
        Assert.Equal(HttpStatusCode.OK, login.Status);
        Assert.Equal("requiresTwoFactor", login.ChallengeStatus);
        Assert.NotNull(login.ChallengeToken);

        var completed = await Phase10Api.CompleteLoginAsync(
            client, login.ChallengeToken!, recoveryCodes[0], csrfToken);
        Assert.Equal(HttpStatusCode.OK, completed.Status);
        Assert.False(string.IsNullOrWhiteSpace(completed.AccessToken));

        var audits = await Phase10Api.AuditForAsync(factory, admin.Id.ToString());
        Assert.Contains(audits, log => log.Action == AuditActions.RecoveryCodeUsed);
        Assert.Contains(audits, log => log.Action == AuditActions.LoginSucceeded);
    }

    [Fact]
    public async Task An_unknown_account_login_records_a_failure_without_a_fabricated_actor()
    {
        var countBefore = await Phase10Api.QueryAsync(factory, db => db.AuditLogs.AsNoTracking()
            .CountAsync(log => log.ResourceId == "unmatched" && log.Action == AuditActions.LoginFailed));
        using var client = Phase10Api.NewClient(factory);

        var login = await Phase10Api.LoginAsync(
            client, $"absent-{Guid.NewGuid():N}@example.com", TestUsers.Password);

        Assert.Equal(HttpStatusCode.Unauthorized, login.Status);
        var countAfter = await Phase10Api.QueryAsync(factory, db => db.AuditLogs.AsNoTracking()
            .CountAsync(log => log.ResourceId == "unmatched" && log.Action == AuditActions.LoginFailed));
        Assert.Equal(countBefore + 1, countAfter);
        var latest = await Phase10Api.QueryAsync(factory, db => db.AuditLogs.AsNoTracking()
            .Where(log => log.ResourceId == "unmatched" && log.Action == AuditActions.LoginFailed)
            .OrderByDescending(log => log.Id)
            .FirstAsync());
        Assert.Equal(AuditOutcomes.Failure, latest.Outcome);
        Assert.Null(latest.ActorId);
    }

    [Fact]
    public async Task An_inactive_account_login_records_a_failure_for_the_known_account()
    {
        var user = await TestUsers.CreateAsync(factory, RbacCatalog.Viewer);
        await Phase10Api.MutateAsync(factory, db => db.Users
            .Where(candidate => candidate.Id == user.Id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(candidate => candidate.IsActive, false)));

        using var client = Phase10Api.NewClient(factory);
        var login = await Phase10Api.LoginAsync(client, user.Email!, TestUsers.Password);

        Assert.Equal(HttpStatusCode.Unauthorized, login.Status);
        var audits = await Phase10Api.AuditForAsync(factory, user.Id.ToString());
        Assert.Contains(audits, log =>
            log.Action == AuditActions.LoginFailed
            && log.Outcome == AuditOutcomes.Failure
            && log.ActorId == user.Id);
    }

    [Fact]
    public async Task Repeated_failed_re_authentication_keeps_the_lockout_counter_and_audits_the_lockout()
    {
        var admin = await TestUsers.CreateAsync(factory, RbacCatalog.Admin);
        var key = await Phase10Api.AuthenticatorKeyAsync(factory, admin.Id);
        Assert.False(string.IsNullOrWhiteSpace(key));
        var maxAttempts = MaxFailedAccessAttempts();
        using var client = Phase10Api.NewClient(factory);
        var bearer = await Phase10Api.LoginWithTotpAsync(client, admin.Email!, TestUsers.Password, key!);

        for (var attempt = 0; attempt < maxAttempts; attempt++)
        {
            using var response = await Phase10Api.PostJsonAsync(
                client,
                "/api/auth/2fa/disable",
                new { password = "Not-The-Password1!", code = "000000" },
                bearer: bearer);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Equal("auth.denied", await Phase10Api.ProblemCodeAsync(response));
        }

        // The failed attempts are Identity state written before the privileged operation rolls back, so they must
        // survive. Reaching the configured limit locks the account and Identity resets the counter at that point,
        // which makes the lockout itself the observable proof that the earlier failures were persisted rather than
        // discarded with the rollback of the privileged operation.
        var state = await Phase10Api.QueryAsync(factory, db => db.Users.AsNoTracking()
            .Where(candidate => candidate.Id == admin.Id)
            .Select(candidate => new { candidate.AccessFailedCount, candidate.LockoutEnd })
            .SingleAsync());
        Assert.NotNull(state.LockoutEnd);
        Assert.Equal(0, state.AccessFailedCount);

        var audits = await Phase10Api.AuditForAsync(factory, admin.Id.ToString());
        Assert.Contains(audits, log =>
            log.Action == AuditActions.AccountLocked && log.Outcome == AuditOutcomes.Failure);
        Assert.Contains(audits, log =>
            log.Action == AuditActions.LoginFailed && log.Outcome == AuditOutcomes.Failure);
    }

    [Fact]
    public async Task The_login_driver_returns_a_usable_session_for_a_privileged_two_factor_login()
    {
        var admin = await TestUsers.CreateAsync(factory, RbacCatalog.Admin);
        using var client = AuthTestDriver.CreateCookieClient(AuthTestDriver.NewHost(factory));

        var session = await AuthTestDriver.LoginAsync(client, admin, expectTwoFactor: true);

        // A privileged account completes the login on the second-factor response, so the session cookie the
        // driver captures must come from that response rather than the challenge response.
        Assert.False(string.IsNullOrWhiteSpace(session.AccessToken));
        Assert.False(string.IsNullOrWhiteSpace(session.RefreshToken));

        using var host = AuthTestDriver.NewHost(factory);
        var (status, refreshedCookie, _) = await AuthTestDriver.SendRefreshAsync(
            host, session.RefreshToken, session.CsrfCookie, session.CsrfToken);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.False(string.IsNullOrWhiteSpace(refreshedCookie));
    }

    private int MaxFailedAccessAttempts()
    {
        using var scope = factory.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<IOptions<IdentityOptions>>()
            .Value.Lockout.MaxFailedAccessAttempts;
    }

    private async Task<string[]> GenerateRecoveryCodesAsync(ApplicationUser user)
    {
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var managed = await users.FindByIdAsync(user.Id.ToString());
        Assert.NotNull(managed);
        var codes = await users.GenerateNewTwoFactorRecoveryCodesAsync(managed!, 10);
        Assert.NotNull(codes);
        return codes!.ToArray();
    }
}
