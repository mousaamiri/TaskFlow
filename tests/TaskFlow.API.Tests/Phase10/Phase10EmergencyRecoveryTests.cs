using System.Net;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow.API.Tests.Infrastructure;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Audit;
using TaskFlow.Application.Rbac;
using TaskFlow.Domain.Identity;

namespace TaskFlow.API.Tests.Phase10;

/// <summary>
/// Emergency administrator recovery. The CLI-only reset clears every second factor, rotates the stamp and
/// access version, revokes sessions and challenges, audits atomically and returns a single-use enrollment
/// authorization that the restricted enrollment path requires. Ineligible or cancelled targets change nothing.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class Phase10EmergencyRecoveryTests(TaskFlowApiFactory factory)
{
    [Fact]
    public async Task Emergency_reset_clears_factors_revokes_sessions_and_requires_authorized_reenrollment()
    {
        var target = await TestUsers.CreateAsync(factory, RbacCatalog.SuperAdmin);
        var sessionId = await TestUsers.CreateSessionAsync(factory, target.Id);
        var versionBefore = await TestUsers.GetAccessVersionAsync(factory, target.Id);

        await Phase10Api.QueryAsync(factory, async db =>
        {
            var snapshot = await db.Users.AsNoTracking()
                .Where(user => user.Id == target.Id)
                .Select(user => new { user.SecurityStamp, user.AccessVersion })
                .SingleAsync();
            var now = DateTimeOffset.UtcNow;
            db.TwoFactorChallenges.Add(TwoFactorChallenge.Create(
                Guid.NewGuid(),
                target.Id,
                TwoFactorChallenge.LoginPurpose,
                RandomNumberGenerator.GetBytes(32),
                now,
                now.AddMinutes(5),
                TwoFactorChallenge.DefaultMaxAttempts,
                snapshot.AccessVersion,
                snapshot.SecurityStamp ?? "stamp"));
            await db.SaveChangesAsync();
            return 0;
        });

        var outcome = await RunEmergencyAsync(target.Email!, "lost device", confirm: true);

        Assert.True(outcome.Succeeded);
        Assert.False(string.IsNullOrWhiteSpace(outcome.RecoveryAuthorization));

        Assert.False(await Phase10Api.TwoFactorEnabledAsync(factory, target.Id));
        Assert.Null(await Phase10Api.AuthenticatorKeyAsync(factory, target.Id));
        Assert.True(
            await TestUsers.GetAccessVersionAsync(factory, target.Id) > versionBefore,
            "The emergency reset must bump the access version.");
        Assert.NotNull((await Phase10Api.QueryAsync(factory, db => db.RefreshSessions.AsNoTracking()
            .SingleAsync(session => session.Id == sessionId))).RevokedAtUtc);
        Assert.False(await Phase10Api.QueryAsync(factory, db => db.TwoFactorChallenges.AsNoTracking()
            .AnyAsync(challenge => challenge.UserId == target.Id && challenge.ConsumedAtUtc == null)));
        Assert.True(await Phase10Api.QueryAsync(factory, db => db.Users.AsNoTracking()
            .Where(user => user.Id == target.Id)
            .Select(user => user.TwoFactorRecoveryAuthorizationHash != null)
            .SingleAsync()));

        var audit = await Phase10Api.AuditForAsync(factory, target.Id.ToString());
        Assert.Contains(
            audit,
            row => row.Action == AuditActions.AuthenticatorEmergencyReset && row.Outcome == AuditOutcomes.Success);

        // The policy still applies: the recovered administrator must re-enroll with the one-time authorization.
        using var client = Phase10Api.NewClient(factory);
        var login = await Phase10Api.LoginAsync(client, target.Email!, TestUsers.Password);
        Assert.Equal("requiresEnrollment", login.ChallengeStatus);

        var (csrfToken, _) = await Phase10Api.CsrfAsync(client);
        using (var denied = await Phase10Api.PostJsonAsync(
            client,
            "/api/auth/2fa/enroll/begin",
            new { challengeToken = login.ChallengeToken },
            csrfToken))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        }

        var setup = await Phase10Api.BeginEnrollmentAsync(
            client, login.ChallengeToken!, csrfToken, outcome.RecoveryAuthorization);
        var code = TotpHelper.Compute(setup.SharedKey, DateTimeOffset.UtcNow);
        var completed = await Phase10Api.ConfirmEnrollmentAsync(client, login.ChallengeToken!, code, csrfToken);
        Assert.False(string.IsNullOrWhiteSpace(completed.AccessToken));
        Assert.True(await Phase10Api.TwoFactorEnabledAsync(factory, target.Id));
    }

    [Fact]
    public async Task Emergency_reset_rejects_an_ineligible_target_and_audits_the_failure()
    {
        var target = await TestUsers.CreateAsync(factory);

        var outcome = await RunEmergencyAsync(target.Email!, "lost device", confirm: true);

        Assert.False(outcome.Succeeded);
        Assert.Equal("emergency.ineligible_target", outcome.ErrorCode);
        Assert.True(await Phase10Api.QueryAsync(factory, db => db.Users.AsNoTracking()
            .Where(user => user.Id == target.Id)
            .Select(user => user.IsActive)
            .SingleAsync()));
        Assert.False(await Phase10Api.TwoFactorEnabledAsync(factory, target.Id));

        var audit = await Phase10Api.AuditForAsync(factory, target.Id.ToString());
        Assert.Contains(
            audit,
            row => row.Action == AuditActions.AuthenticatorEmergencyReset && row.Outcome == AuditOutcomes.Failure);
    }

    [Fact]
    public async Task Emergency_reset_cancelled_by_the_operator_changes_nothing()
    {
        var target = await TestUsers.CreateAsync(factory, RbacCatalog.Admin);
        await TestUsers.CreateSessionAsync(factory, target.Id);
        var keyBefore = await Phase10Api.AuthenticatorKeyAsync(factory, target.Id);
        Assert.False(string.IsNullOrWhiteSpace(keyBefore));
        var accessVersionBefore = await Phase10Api.QueryAsync(factory, db => db.Users.AsNoTracking()
            .Where(user => user.Id == target.Id)
            .Select(user => user.AccessVersion)
            .SingleAsync());
        var sessionsBefore = await Phase10Api.QueryAsync(factory, db => db.RefreshSessions.AsNoTracking()
            .CountAsync(session => session.UserId == target.Id));
        Assert.Equal(1, sessionsBefore);
        var auditsBefore = await Phase10Api.AuditForAsync(factory, target.Id.ToString());

        var outcome = await RunEmergencyAsync(target.Email!, "lost device", confirm: false);

        Assert.False(outcome.Succeeded);
        Assert.Equal("emergency.cancelled", outcome.ErrorCode);
        Assert.True(await Phase10Api.TwoFactorEnabledAsync(factory, target.Id));
        Assert.Equal(keyBefore, await Phase10Api.AuthenticatorKeyAsync(factory, target.Id));
        Assert.Equal(accessVersionBefore, await Phase10Api.QueryAsync(factory, db => db.Users.AsNoTracking()
            .Where(user => user.Id == target.Id)
            .Select(user => user.AccessVersion)
            .SingleAsync()));
        Assert.Equal(sessionsBefore, await Phase10Api.QueryAsync(factory, db => db.RefreshSessions.AsNoTracking()
            .CountAsync(session => session.UserId == target.Id)));
        var auditsAfter = await Phase10Api.AuditForAsync(factory, target.Id.ToString());
        Assert.Equal(auditsBefore.Count + 1, auditsAfter.Count);
        Assert.Contains(auditsAfter, row =>
            row.Action == AuditActions.AuthenticatorEmergencyReset && row.Outcome == AuditOutcomes.Failure);
        Assert.DoesNotContain(auditsAfter, row =>
            row.Action == AuditActions.AuthenticatorEmergencyReset && row.Outcome == AuditOutcomes.Success);
    }

    [Fact]
    public async Task Emergency_authorization_cannot_be_reused_for_a_second_enrollment_begin()
    {
        var target = await TestUsers.CreateAsync(factory, RbacCatalog.SuperAdmin);
        var outcome = await RunEmergencyAsync(target.Email!, "lost device", confirm: true);
        Assert.True(outcome.Succeeded);
        Assert.False(string.IsNullOrWhiteSpace(outcome.RecoveryAuthorization));

        using var client = Phase10Api.NewClient(factory);
        var firstLogin = await Phase10Api.LoginAsync(client, target.Email!, TestUsers.Password);
        Assert.Equal("requiresEnrollment", firstLogin.ChallengeStatus);
        var (csrfToken, _) = await Phase10Api.CsrfAsync(client);
        var setup = await Phase10Api.BeginEnrollmentAsync(
            client, firstLogin.ChallengeToken!, csrfToken, outcome.RecoveryAuthorization);
        Assert.False(string.IsNullOrWhiteSpace(setup.SharedKey));

        // A fresh login consumes the first enrollment challenge and issues a new one; the one-time authorization
        // has already been honoured and must no longer be accepted.
        var secondLogin = await Phase10Api.LoginAsync(client, target.Email!, TestUsers.Password);
        Assert.Equal("requiresEnrollment", secondLogin.ChallengeStatus);
        var (secondCsrf, _) = await Phase10Api.CsrfAsync(client);
        using var denied = await Phase10Api.PostJsonAsync(
            client,
            "/api/auth/2fa/enroll/begin",
            new
            {
                challengeToken = secondLogin.ChallengeToken,
                recoveryAuthorization = outcome.RecoveryAuthorization,
            },
            secondCsrf);
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        Assert.Equal("auth.denied", await Phase10Api.ProblemCodeAsync(denied));
    }

    [Fact]
    public async Task Emergency_recovery_can_be_reissued_when_enrollment_was_interrupted()
    {
        var target = await TestUsers.CreateAsync(factory, RbacCatalog.SuperAdmin);
        var first = await RunEmergencyAsync(target.Email!, "lost device", confirm: true);
        Assert.True(first.Succeeded);
        Assert.False(string.IsNullOrWhiteSpace(first.RecoveryAuthorization));

        using var client = Phase10Api.NewClient(factory);
        var login = await Phase10Api.LoginAsync(client, target.Email!, TestUsers.Password);
        Assert.Equal("requiresEnrollment", login.ChallengeStatus);
        var (csrfToken, _) = await Phase10Api.CsrfAsync(client);
        var setup = await Phase10Api.BeginEnrollmentAsync(
            client, login.ChallengeToken!, csrfToken, first.RecoveryAuthorization);
        Assert.False(string.IsNullOrWhiteSpace(setup.SharedKey));

        // Enrollment was interrupted after begin: 2FA is still disabled and the one-time authorization is spent.
        // The operator must be able to re-run the CLI rather than leaving the account permanently stranded.
        var second = await RunEmergencyAsync(target.Email!, "enrollment interrupted", confirm: true);
        Assert.True(second.Succeeded);
        Assert.False(string.IsNullOrWhiteSpace(second.RecoveryAuthorization));
        Assert.NotEqual(first.RecoveryAuthorization, second.RecoveryAuthorization);
    }

    [Fact]
    public async Task Emergency_reset_audit_trace_carries_the_cli_operator_identity()
    {
        using (var scope = factory.Services.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<ITraceContext>().SetAmbientTraceId(null);
        }

        var unattributed = await TestUsers.CreateAsync(factory, RbacCatalog.SuperAdmin);
        var unattributedOutcome = await RunEmergencyAsync(unattributed.Email!, "lost device", confirm: true);
        Assert.True(unattributedOutcome.Succeeded);
        var unattributedAudit = await Phase10Api.AuditForAsync(factory, unattributed.Id.ToString());
        var unattributedRow = Assert.Single(
            unattributedAudit,
            row => row.Action == AuditActions.AuthenticatorEmergencyReset && row.Outcome == AuditOutcomes.Success);
        Assert.Equal("none", unattributedRow.TraceId);

        const string operatorTrace = "cli:test-operator@test-host";
        using (var scope = factory.Services.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<ITraceContext>().SetAmbientTraceId(operatorTrace);
        }

        var attributed = await TestUsers.CreateAsync(factory, RbacCatalog.SuperAdmin);
        var attributedOutcome = await RunEmergencyAsync(attributed.Email!, "lost device", confirm: true);
        Assert.True(attributedOutcome.Succeeded);
        var attributedAudit = await Phase10Api.AuditForAsync(factory, attributed.Id.ToString());
        var attributedRow = Assert.Single(
            attributedAudit,
            row => row.Action == AuditActions.AuthenticatorEmergencyReset && row.Outcome == AuditOutcomes.Success);
        Assert.Equal(operatorTrace, attributedRow.TraceId);
    }

    private async Task<EmergencyRecoveryOutcome> RunEmergencyAsync(string email, string reason, bool confirm)
    {
        using var scope = factory.Services.CreateScope();
        var emergency = scope.ServiceProvider.GetRequiredService<IEmergencyRecoveryService>();
        return await emergency.ExecuteAsync(email, reason, _ => confirm, CancellationToken.None);
    }
}
