using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TaskFlow.API.Tests.Infrastructure;
using TaskFlow.API.Tests.Phase10;
using TaskFlow.Application.Audit;
using TaskFlow.Application.Rbac;
using TaskFlow.Infrastructure.Identity;

namespace TaskFlow.API.Tests.Phase12;

/// <summary>
/// Redaction and audit-separation coverage over the real SQL-backed pipeline: every fake secret driven through
/// login, lockout, two-factor, refresh reuse and a denied privileged operation must stay out of both the
/// diagnostic log stream and the persisted audit rows, while the sensitive events themselves are still audited.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class Phase12LoggingRedactionTests(TaskFlowApiFactory factory)
{
    private const string FakeWrongPassword = "Phase12-Wrong-Password-Not-Real!";
    private const string UnknownEmailPassword = "Phase12-Unknown-Email-Password!";

    [Fact]
    public async Task Auth_and_authorization_flows_keep_secrets_out_of_diagnostic_logs_and_audit_rows()
    {
        var capture = new CapturingLoggerProvider();
        using var host = factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddSingleton<ILoggerProvider>(capture)));

        var longSecrets = new List<string> { FakeWrongPassword, TestUsers.Password };
        var numericSecrets = new List<string>();

        var connectionStrings = ReadConnectionStrings(host);
        Assert.NotEmpty(connectionStrings);
        longSecrets.AddRange(connectionStrings);
        foreach (var connectionString in connectionStrings)
        {
            AddSecret(longSecrets, new SqlConnectionStringBuilder(connectionString).Password);
        }

        // 1. Wrong-password login for a known account.
        var wrongPasswordUser = await TestUsers.CreateAsync(factory);
        longSecrets.Add(wrongPasswordUser.Email!);
        using (var client = Phase10Api.NewClient(host))
        {
            var (csrfToken, csrfCookie) = await Phase10Api.CsrfAsync(client);
            AddSecret(longSecrets, csrfToken);
            AddSecret(longSecrets, csrfCookie);
            using var response = await Phase10Api.PostJsonAsync(
                client,
                "/api/auth/login",
                new { email = wrongPasswordUser.Email, password = FakeWrongPassword },
                csrfToken);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        // 2. Lockout after the configured five failures.
        var lockoutUser = await TestUsers.CreateAsync(factory);
        longSecrets.Add(lockoutUser.Email!);
        using (var client = Phase10Api.NewClient(host))
        {
            var (csrfToken, csrfCookie) = await Phase10Api.CsrfAsync(client);
            AddSecret(longSecrets, csrfToken);
            AddSecret(longSecrets, csrfCookie);
            for (var attempt = 0; attempt < 5; attempt++)
            {
                using var response = await Phase10Api.PostJsonAsync(
                    client,
                    "/api/auth/login",
                    new { email = lockoutUser.Email, password = FakeWrongPassword },
                    csrfToken);
                Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            }
        }

        // 3. Two-factor challenge rejection, then a successful TOTP login.
        var totpAdmin = await TestUsers.CreateAsync(factory, RbacCatalog.Admin);
        longSecrets.Add(totpAdmin.Email!);
        var authenticatorKey = await Phase10Api.AuthenticatorKeyAsync(factory, totpAdmin.Id);
        Assert.False(string.IsNullOrWhiteSpace(authenticatorKey));
        string totpAdminAccessToken;
        using (var client = Phase10Api.NewClient(host))
        {
            var (csrfToken, csrfCookie) = await Phase10Api.CsrfAsync(client);
            AddSecret(longSecrets, csrfToken);
            AddSecret(longSecrets, csrfCookie);
            var rejectedLogin = await Phase10Api.LoginAsync(client, totpAdmin.Email!, TestUsers.Password);
            Assert.Equal("requiresTwoFactor", rejectedLogin.ChallengeStatus);
            Assert.NotNull(rejectedLogin.ChallengeToken);
            AddSecret(longSecrets, rejectedLogin.ChallengeToken);
            var initialValidCode = TotpHelper.Compute(authenticatorKey!, DateTimeOffset.UtcNow);
            var wrongCode = initialValidCode == "000000" ? "111111" : "000000";
            numericSecrets.Add(wrongCode);
            var rejected = await Phase10Api.CompleteLoginAsync(
                client, rejectedLogin.ChallengeToken!, wrongCode, csrfToken);
            Assert.Equal(HttpStatusCode.Unauthorized, rejected.Status);

            var acceptedLogin = await Phase10Api.LoginAsync(client, totpAdmin.Email!, TestUsers.Password);
            Assert.Equal("requiresTwoFactor", acceptedLogin.ChallengeStatus);
            Assert.NotNull(acceptedLogin.ChallengeToken);
            AddSecret(longSecrets, acceptedLogin.ChallengeToken);
            var validCode = TotpHelper.Compute(authenticatorKey!, DateTimeOffset.UtcNow);
            numericSecrets.Add(validCode);
            var accepted = await Phase10Api.CompleteLoginAsync(
                client, acceptedLogin.ChallengeToken!, validCode, csrfToken);
            Assert.Equal(HttpStatusCode.OK, accepted.Status);
            Assert.False(string.IsNullOrWhiteSpace(accepted.AccessToken));
            Assert.False(string.IsNullOrWhiteSpace(accepted.RefreshCookie));
            totpAdminAccessToken = accepted.AccessToken!;
            longSecrets.Add(totpAdminAccessToken);
            longSecrets.Add(accepted.RefreshCookie!);
        }

        // 4. Recovery-code login.
        var recoveryAdmin = await TestUsers.CreateAsync(factory, RbacCatalog.Admin);
        longSecrets.Add(recoveryAdmin.Email!);
        var recoveryCodes = await GenerateRecoveryCodesAsync(recoveryAdmin);
        var recoveryCode = recoveryCodes[0];
        longSecrets.Add(recoveryCode);
        using (var client = Phase10Api.NewClient(host))
        {
            var (csrfToken, csrfCookie) = await Phase10Api.CsrfAsync(client);
            AddSecret(longSecrets, csrfToken);
            AddSecret(longSecrets, csrfCookie);
            var login = await Phase10Api.LoginAsync(client, recoveryAdmin.Email!, TestUsers.Password);
            Assert.Equal("requiresTwoFactor", login.ChallengeStatus);
            Assert.NotNull(login.ChallengeToken);
            AddSecret(longSecrets, login.ChallengeToken);
            var accepted = await Phase10Api.CompleteLoginAsync(
                client, login.ChallengeToken!, recoveryCode, csrfToken);
            Assert.Equal(HttpStatusCode.OK, accepted.Status);
            Assert.False(string.IsNullOrWhiteSpace(accepted.AccessToken));
            Assert.False(string.IsNullOrWhiteSpace(accepted.RefreshCookie));
            longSecrets.Add(accepted.AccessToken!);
            longSecrets.Add(accepted.RefreshCookie!);
        }

        // 5. Refresh-token rotation followed by reuse of the original token.
        var refreshUser = await TestUsers.CreateAsync(factory);
        longSecrets.Add(refreshUser.Email!);
        using (var client = AuthTestDriver.CreateCookieClient(host))
        {
            var session = await AuthTestDriver.LoginAsync(client, refreshUser);
            longSecrets.Add(session.AccessToken);
            longSecrets.Add(session.RefreshToken);
            AddSecret(longSecrets, session.CsrfToken);
            AddSecret(longSecrets, session.CsrfCookie);
            var (rotatedStatus, successorCookie, _) = await AuthTestDriver.SendRefreshAsync(
                host, session.RefreshToken, session.CsrfCookie, session.CsrfToken);
            Assert.Equal(HttpStatusCode.OK, rotatedStatus);
            Assert.False(string.IsNullOrWhiteSpace(successorCookie));
            longSecrets.Add(successorCookie!);
            var (reuseStatus, _, _) = await AuthTestDriver.SendRefreshAsync(
                host, session.RefreshToken, session.CsrfCookie, session.CsrfToken);
            Assert.Equal(HttpStatusCode.Unauthorized, reuseStatus);
        }

        // 6. Denied (403) privileged operation: an administrator cannot deactivate their own account.
        using (var adminClient = Phase10Api.NewClient(host, handleCookies: false))
        {
            adminClient.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", totpAdminAccessToken);
            using var denied = await adminClient.PostAsync(
                $"/api/admin/users/{totpAdmin.Id}/deactivate", content: null);
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            Assert.Equal("account.self_deactivation", await Phase10Api.ProblemCodeAsync(denied));
        }

        // Diagnostic logs must never carry any of the fake secrets.
        var entries = capture.Entries.ToArray();
        Assert.NotEmpty(entries);
        foreach (var entry in entries)
        {
            var text = $"{entry.Message}\n{entry.StateText}\n{entry.Exception}";
            foreach (var secret in longSecrets)
            {
                Assert.DoesNotContain(secret, text, StringComparison.Ordinal);
            }

            foreach (var code in numericSecrets)
            {
                Assert.DoesNotMatch(BoundaryPattern(code), text);
            }
        }

        // Audit is a separate, persisted record: the sensitive events exist as rows even though the HTTP
        // responses were 401/403, and those rows carry no secret values.
        var userIds = new[]
        {
            wrongPasswordUser.Id,
            lockoutUser.Id,
            totpAdmin.Id,
            recoveryAdmin.Id,
            refreshUser.Id,
        };
        var auditRows = await Phase10Api.QueryAsync(host, db => db.AuditLogs.AsNoTracking()
            .Where(log => log.ActorId != null && userIds.Contains(log.ActorId.Value))
            .ToListAsync());

        Assert.Contains(auditRows, row =>
            row.ActorId == wrongPasswordUser.Id
            && row.Action == AuditActions.LoginFailed
            && row.Outcome == AuditOutcomes.Failure);
        Assert.Contains(auditRows, row =>
            row.ActorId == lockoutUser.Id
            && row.Action == AuditActions.LoginFailed
            && row.Outcome == AuditOutcomes.Failure);
        Assert.Contains(auditRows, row =>
            row.ActorId == lockoutUser.Id
            && row.Action == AuditActions.AccountLocked
            && row.Outcome == AuditOutcomes.Failure);
        Assert.Contains(auditRows, row =>
            row.ActorId == totpAdmin.Id
            && row.Action == AuditActions.TwoFactorChallengeFailed
            && row.Outcome == AuditOutcomes.Failure);
        Assert.Contains(auditRows, row =>
            row.ActorId == totpAdmin.Id
            && row.Action == AuditActions.TwoFactorChallengeCompleted
            && row.Outcome == AuditOutcomes.Success);
        Assert.Contains(auditRows, row =>
            row.ActorId == totpAdmin.Id
            && row.Action == AuditActions.LoginSucceeded
            && row.Outcome == AuditOutcomes.Success);
        Assert.Contains(auditRows, row =>
            row.ActorId == recoveryAdmin.Id
            && row.Action == AuditActions.RecoveryCodeUsed
            && row.Outcome == AuditOutcomes.Success);
        Assert.Contains(auditRows, row =>
            row.ActorId == refreshUser.Id
            && row.Action == AuditActions.RefreshTokenReuseDetected
            && row.Outcome == AuditOutcomes.Failure);
        Assert.Contains(auditRows, row =>
            row.ActorId == totpAdmin.Id
            && row.Action == AuditActions.SensitiveDenial
            && row.Outcome == AuditOutcomes.Denied);

        foreach (var row in auditRows)
        {
            var text = $"{row.Action}\n{row.ResourceType}\n{row.ResourceId}\n{row.Outcome}\n{row.TraceId}";
            foreach (var secret in longSecrets)
            {
                Assert.DoesNotContain(secret, text, StringComparison.Ordinal);
            }

            foreach (var code in numericSecrets)
            {
                Assert.DoesNotMatch(BoundaryPattern(code), text);
            }
        }
    }

    [Fact]
    public async Task Unknown_email_login_audit_uses_a_non_personal_marker_and_never_stores_the_email()
    {
        var capture = new CapturingLoggerProvider();
        using var host = factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddSingleton<ILoggerProvider>(capture)));

        var email = $"phase12-unknown-{Guid.NewGuid():N}@example.com";
        using (var client = Phase10Api.NewClient(host))
        {
            var (csrfToken, _) = await Phase10Api.CsrfAsync(client);
            using var response = await Phase10Api.PostJsonAsync(
                client,
                "/api/auth/login",
                new { email, password = UnknownEmailPassword },
                csrfToken);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        var auditRows = await Phase10Api.QueryAsync(host, db => db.AuditLogs.AsNoTracking()
            .Where(log => log.Action == AuditActions.LoginFailed && log.ResourceId == "unmatched")
            .OrderByDescending(log => log.Id)
            .Take(10)
            .ToListAsync());
        Assert.NotEmpty(auditRows);
        Assert.All(auditRows, row =>
        {
            Assert.Null(row.ActorId);
            Assert.Equal("unmatched", row.ResourceId);
            var text = $"{row.Action}\n{row.ResourceType}\n{row.ResourceId}\n{row.Outcome}\n{row.TraceId}";
            Assert.DoesNotContain(email, text, StringComparison.Ordinal);
            Assert.DoesNotContain(UnknownEmailPassword, text, StringComparison.Ordinal);
        });

        Assert.All(capture.Entries, entry =>
        {
            var text = $"{entry.Message}\n{entry.StateText}\n{entry.Exception}";
            Assert.DoesNotContain(email, text, StringComparison.Ordinal);
            Assert.DoesNotContain(UnknownEmailPassword, text, StringComparison.Ordinal);
        });
    }

    private static string BoundaryPattern(string code) =>
        $@"(?<![0-9A-Za-z]){Regex.Escape(code)}(?![0-9A-Za-z])";

    private static void AddSecret(List<string> secrets, string? value)
    {
        if (!string.IsNullOrEmpty(value))
        {
            secrets.Add(value);
        }
    }

    private static IReadOnlyList<string> ReadConnectionStrings(WebApplicationFactory<Program> host)
    {
        var configuration = host.Services.GetRequiredService<IConfiguration>();
        return new[]
            {
                configuration.GetConnectionString("TaskFlow"),
                configuration.GetConnectionString("TaskFlowTests"),
            }
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value!)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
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

    private sealed record CapturedLog(
        LogLevel Level,
        string Category,
        string Message,
        string StateText,
        Exception? Exception);

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public ConcurrentQueue<CapturedLog> Entries { get; } = new();

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(categoryName, Entries);

        public void Dispose()
        {
        }

        private sealed class CapturingLogger(string category, ConcurrentQueue<CapturedLog> entries) : ILogger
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
                entries.Enqueue(new CapturedLog(
                    logLevel,
                    category,
                    formatter(state, exception),
                    state is null ? string.Empty : state.ToString() ?? string.Empty,
                    exception));
            }
        }
    }
}
