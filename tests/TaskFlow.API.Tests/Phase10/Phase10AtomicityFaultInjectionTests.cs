using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TaskFlow.API.Tests.Infrastructure;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Audit;
using TaskFlow.Application.Rbac;
using TaskFlow.Domain.Audit;
using TaskFlow.Infrastructure.Persistence;

namespace TaskFlow.API.Tests.Phase10;

/// <summary>
/// Proves that a security change and its audit record commit or roll back together. A real SaveChanges interceptor
/// fails the audit insert inside the caller's transaction, and the resulting database state shows the whole
/// operation rolled back. It also proves the deliberately independent audit path never replaces the security
/// outcome when its own write fails.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class Phase10AtomicityFaultInjectionTests(TaskFlowApiFactory factory)
{
    [Fact]
    public async Task Deactivation_rolls_back_the_user_change_when_the_audit_insert_fails()
    {
        var admin = await TestUsers.CreateAsync(factory, RbacCatalog.Admin);
        var sessionId = await TestUsers.CreateSessionAsync(factory, admin.Id);
        var versionBefore = await TestUsers.GetAccessVersionAsync(factory, admin.Id);

        var interceptor = new FailOnAuditInsertInterceptor();
        using var host = CreateHostWithAuditFailure(interceptor);
        using (var scope = host.Services.CreateScope())
        {
            var status = scope.ServiceProvider.GetRequiredService<IAccountStatusService>();
            await Assert.ThrowsAsync<SimulatedAuditFailureException>(
                () => status.SetActiveAsync(admin.Id, false, CancellationToken.None, actorId: null));
        }

        Assert.True(interceptor.Failures > 0, "The audit insert was expected to be attempted and fail.");
        Assert.True(await Phase10Api.QueryAsync(factory, db => db.Users.AsNoTracking()
            .Where(user => user.Id == admin.Id)
            .Select(user => user.IsActive)
            .SingleAsync()));
        Assert.Equal(versionBefore, await TestUsers.GetAccessVersionAsync(factory, admin.Id));
        Assert.Null((await Phase10Api.QueryAsync(factory, db => db.RefreshSessions.AsNoTracking()
            .SingleAsync(session => session.Id == sessionId))).RevokedAtUtc);
        var audits = await Phase10Api.AuditForAsync(factory, admin.Id.ToString());
        Assert.DoesNotContain(audits, log => log.Action == AuditActions.AccountDeactivated);
    }

    [Fact]
    public async Task Emergency_recovery_rolls_back_every_change_when_the_audit_insert_fails()
    {
        var target = await TestUsers.CreateAsync(factory, RbacCatalog.SuperAdmin);
        var keyBefore = await Phase10Api.AuthenticatorKeyAsync(factory, target.Id);
        var versionBefore = await TestUsers.GetAccessVersionAsync(factory, target.Id);
        var sessionId = await TestUsers.CreateSessionAsync(factory, target.Id);
        var stampBefore = await Phase10Api.QueryAsync(factory, db => db.Users.AsNoTracking()
            .Where(user => user.Id == target.Id)
            .Select(user => user.SecurityStamp)
            .SingleAsync());

        var interceptor = new FailOnAuditInsertInterceptor();
        using var host = CreateHostWithAuditFailure(interceptor);
        using (var scope = host.Services.CreateScope())
        {
            var emergency = scope.ServiceProvider.GetRequiredService<IEmergencyRecoveryService>();
            await Assert.ThrowsAsync<SimulatedAuditFailureException>(
                () => emergency.ExecuteAsync(target.Email!, "lost device", _ => true, CancellationToken.None));
        }

        Assert.True(interceptor.Failures > 0, "The audit insert was expected to be attempted and fail.");
        Assert.True(await Phase10Api.TwoFactorEnabledAsync(factory, target.Id));
        Assert.Equal(keyBefore, await Phase10Api.AuthenticatorKeyAsync(factory, target.Id));
        Assert.Equal(versionBefore, await TestUsers.GetAccessVersionAsync(factory, target.Id));
        Assert.Equal(stampBefore, await Phase10Api.QueryAsync(factory, db => db.Users.AsNoTracking()
            .Where(user => user.Id == target.Id)
            .Select(user => user.SecurityStamp)
            .SingleAsync()));
        Assert.Null((await Phase10Api.QueryAsync(factory, db => db.RefreshSessions.AsNoTracking()
            .SingleAsync(session => session.Id == sessionId))).RevokedAtUtc);
        Assert.False(await Phase10Api.QueryAsync(factory, db => db.Users.AsNoTracking()
            .Where(user => user.Id == target.Id)
            .Select(user => user.TwoFactorRecoveryAuthorizationHash != null)
            .SingleAsync()));
        Assert.True(await Phase10Api.QueryAsync(factory, db => db.UserTokens.AsNoTracking()
            .CountAsync(token => token.UserId == target.Id && token.Name == "RecoveryCodes")) > 0);
        var audits = await Phase10Api.AuditForAsync(factory, target.Id.ToString());
        Assert.DoesNotContain(
            audits,
            log => log.Action == AuditActions.AuthenticatorEmergencyReset && log.Outcome == AuditOutcomes.Success);
    }

    [Fact]
    public async Task Independent_audit_failure_does_not_replace_the_security_outcome()
    {
        var user = await TestUsers.CreateAsync(factory, RbacCatalog.Viewer);
        await Phase10Api.MutateAsync(factory, db => db.Users
            .Where(candidate => candidate.Id == user.Id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(candidate => candidate.IsActive, false)));

        var interceptor = new FailOnAuditInsertInterceptor();
        using var host = CreateHostWithAuditFailure(interceptor);
        using var client = Phase10Api.NewClient(host);
        var login = await Phase10Api.LoginAsync(client, user.Email!, TestUsers.Password);

        // The independent audit write fails, but it is swallowed: the login still returns its real 401 outcome
        // instead of surfacing a 500 or a fabricated success.
        Assert.Equal(HttpStatusCode.Unauthorized, login.Status);
        Assert.True(interceptor.Failures > 0, "The independent audit write was expected to be attempted and fail.");
        var audits = await Phase10Api.AuditForAsync(factory, user.Id.ToString());
        Assert.DoesNotContain(audits, log => log.Action == AuditActions.LoginFailed);
    }

    [Fact]
    public async Task Reuse_revocation_survives_an_independent_audit_failure()
    {
        var user = await TestUsers.CreateAsync(factory, RbacCatalog.Viewer);
        var interceptor = new FailOnAuditInsertInterceptor(
            log => log.Action == AuditActions.RefreshTokenReuseDetected);
        using var host = CreateHostWithAuditFailure(interceptor);
        using var client = AuthTestDriver.CreateCookieClient(host);
        var first = await AuthTestDriver.LoginAsync(client, user);

        var (rotateStatus, rotated, _) = await AuthTestDriver.SendRefreshAsync(
            host, first.RefreshToken, first.CsrfCookie, first.CsrfToken);
        Assert.Equal(HttpStatusCode.OK, rotateStatus);
        Assert.False(string.IsNullOrEmpty(rotated));

        // Replaying the consumed token must revoke the family and return 401 even though the independent audit
        // write fails inside the same request.
        var (replayStatus, _, _) = await AuthTestDriver.SendRefreshAsync(
            host, first.RefreshToken, first.CsrfCookie, first.CsrfToken);
        Assert.Equal(HttpStatusCode.Unauthorized, replayStatus);
        Assert.True(interceptor.Failures > 0, "The independent reuse audit was expected to be attempted and fail.");

        var session = await Phase10Api.QueryAsync(factory, db => db.RefreshSessions.AsNoTracking()
            .Where(candidate => candidate.UserId == user.Id)
            .OrderByDescending(candidate => candidate.CreatedAtUtc)
            .FirstAsync());
        Assert.NotNull(session.RevokedAtUtc);
        Assert.Equal("reuse_detected", session.RevocationReason);
        var audits = await Phase10Api.AuditForAsync(factory, user.Id.ToString());
        Assert.DoesNotContain(audits, log => log.Action == AuditActions.RefreshTokenReuseDetected);
    }

    private WebApplicationFactory<Program> CreateHostWithAuditFailure(FailOnAuditInsertInterceptor interceptor) =>
        factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
            {
                var connectionString = factory.Services
                    .GetRequiredService<IConfiguration>()
                    .GetConnectionString("TaskFlowTests")!;
                services.RemoveAll(typeof(DbContextOptions<TaskFlowDbContext>));
                services.RemoveAll(typeof(IDbContextOptionsConfiguration<TaskFlowDbContext>));
                services.AddDbContext<TaskFlowDbContext>(options =>
                    options.UseSqlServer(connectionString).AddInterceptors(interceptor));
            }));

    private sealed class SimulatedAuditFailureException : InvalidOperationException
    {
        public SimulatedAuditFailureException()
            : base("Simulated audit insert failure.")
        {
        }
    }

    private sealed class FailOnAuditInsertInterceptor(Func<AuditLog, bool>? shouldFail = null) : SaveChangesInterceptor
    {
        private readonly Func<AuditLog, bool> _shouldFail = shouldFail ?? (_ => true);

        public int Failures { get; private set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            var offending = eventData.Context!.ChangeTracker.Entries<AuditLog>()
                .Where(entry => entry.State == EntityState.Added)
                .Any(entry => _shouldFail(entry.Entity));
            if (offending)
            {
                Failures++;
                throw new SimulatedAuditFailureException();
            }

            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }
}
