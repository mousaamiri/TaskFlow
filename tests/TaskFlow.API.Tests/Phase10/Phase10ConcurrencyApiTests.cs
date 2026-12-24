using System.Net;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using TaskFlow.API.Tests.Infrastructure;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Audit;
using TaskFlow.Application.Rbac;
using TaskFlow.Infrastructure.Identity;
using TaskFlow.Infrastructure.Persistence;

namespace TaskFlow.API.Tests.Phase10;

/// <summary>
/// Real concurrency acceptance tests for the Phase 10 second-factor flows. Every scenario releases two real
/// HTTPS requests at the same instant (or parks a request inside the per-user application-lock boundary) and
/// asserts the resulting security invariant over the real SQL Server state. A sequential pair of requests is
/// never presented as a concurrency proof.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class Phase10ConcurrencyApiTests(TaskFlowApiFactory factory)
{
    [Fact]
    public async Task Two_concurrent_completions_of_one_challenge_yield_exactly_one_session()
    {
        var user = await TestUsers.CreateAsync(factory, RbacCatalog.Admin);
        var key = await Phase10Api.AuthenticatorKeyAsync(factory, user.Id);
        Assert.False(string.IsNullOrWhiteSpace(key));

        using var bootstrap = Phase10Api.NewClient(factory);
        var login = await Phase10Api.LoginAsync(bootstrap, user.Email!, TestUsers.Password);
        Assert.Equal("requiresTwoFactor", login.ChallengeStatus);
        var challenge = login.ChallengeToken!;
        var code = TotpHelper.Compute(key!, DateTimeOffset.UtcNow);

        var gate = new ReleaseGate(2);
        var results = await Task.WhenAll(
            CompleteAsync(gate, challenge, code),
            CompleteAsync(gate, challenge, code));

        Assert.Equal(1, results.Count(result => result.Status == HttpStatusCode.OK));
        Assert.Equal(1, results.Count(result => result.Status == HttpStatusCode.Unauthorized));
        var winner = results.Single(result => result.Status == HttpStatusCode.OK);
        Assert.False(string.IsNullOrWhiteSpace(winner.AccessToken));
        Assert.False(string.IsNullOrWhiteSpace(winner.RefreshCookie));

        var sessions = await Phase10Api.QueryAsync(factory, db => db.RefreshSessions.AsNoTracking()
            .Where(session => session.UserId == user.Id)
            .ToListAsync());
        var session = Assert.Single(sessions);
        Assert.Null(session.RevokedAtUtc);
    }

    [Fact]
    public async Task The_same_totp_code_cannot_complete_two_live_concurrent_challenges()
    {
        var user = await TestUsers.CreateAsync(factory, RbacCatalog.Admin);
        var key = await Phase10Api.AuthenticatorKeyAsync(factory, user.Id);
        Assert.False(string.IsNullOrWhiteSpace(key));

        // A password login consumes any earlier open challenge, so the second challenge is seeded directly and
        // both are provably live when the two completions race.
        string challengeA;
        using (var first = Phase10Api.NewClient(factory))
        {
            var login = await Phase10Api.LoginAsync(first, user.Email!, TestUsers.Password);
            challengeA = login.ChallengeToken ?? throw new InvalidOperationException("The first login issued no challenge.");
        }

        var challengeB = await Phase10Api.SeedLiveLoginChallengeAsync(factory, user.Id);
        Assert.Equal(2, await Phase10Api.LiveChallengeCountAsync(factory, user.Id));

        var code = TotpHelper.Compute(key!, DateTimeOffset.UtcNow);
        var gate = new ReleaseGate(2);
        var results = await Task.WhenAll(
            CompleteAsync(gate, challengeA, code),
            CompleteAsync(gate, challengeB, code));

        Assert.Equal(1, results.Count(result => result.Status == HttpStatusCode.OK));
        Assert.Equal(1, results.Count(result => result.Status == HttpStatusCode.Unauthorized));

        // Exactly one session and a populated replay ring: the accepted code cannot be presented again while
        // the authenticator provider still accepts its window.
        var sessions = await Phase10Api.QueryAsync(factory, db => db.RefreshSessions.AsNoTracking()
            .Where(session => session.UserId == user.Id)
            .ToListAsync());
        Assert.Single(sessions);
        var ring = await Phase10Api.QueryAsync(factory, db => db.Users.AsNoTracking()
            .Where(item => item.Id == user.Id)
            .Select(item => item.LastAcceptedTwoFactorCodeHashes)
            .SingleAsync());
        Assert.False(string.IsNullOrWhiteSpace(ring));
    }

    [Fact]
    public async Task Two_concurrent_redemptions_of_one_recovery_code_yield_exactly_one_session()
    {
        var user = await TestUsers.CreateAsync(factory, RbacCatalog.Admin);
        var key = await Phase10Api.AuthenticatorKeyAsync(factory, user.Id);
        Assert.False(string.IsNullOrWhiteSpace(key));

        string recoveryCode;
        using (var scope = factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var managed = await users.FindByIdAsync(user.Id.ToString());
            Assert.NotNull(managed);
            var codes = (await users.GenerateNewTwoFactorRecoveryCodesAsync(managed, 10) ?? []).ToArray();
            Assert.NotEmpty(codes);
            recoveryCode = codes[0];
        }

        string challengeA;
        using (var first = Phase10Api.NewClient(factory))
        {
            var login = await Phase10Api.LoginAsync(first, user.Email!, TestUsers.Password);
            challengeA = login.ChallengeToken ?? throw new InvalidOperationException("The first login issued no challenge.");
        }

        // A password login consumes the earlier challenge, so the second is seeded directly and both are
        // provably open when the redemptions race.
        var challengeB = await Phase10Api.SeedLiveLoginChallengeAsync(factory, user.Id);
        Assert.Equal(2, await Phase10Api.LiveChallengeCountAsync(factory, user.Id));

        var gate = new ReleaseGate(2);
        var results = await Task.WhenAll(
            CompleteAsync(gate, challengeA, recoveryCode),
            CompleteAsync(gate, challengeB, recoveryCode));

        Assert.Equal(1, results.Count(result => result.Status == HttpStatusCode.OK));
        Assert.Equal(1, results.Count(result => result.Status == HttpStatusCode.Unauthorized));

        // A recovery-code login is a full security event: every other open challenge is consumed and exactly
        // one fresh, unrevoked session exists.
        var sessions = await Phase10Api.QueryAsync(factory, db => db.RefreshSessions.AsNoTracking()
            .Where(session => session.UserId == user.Id)
            .ToListAsync());
        var session = Assert.Single(sessions);
        Assert.Null(session.RevokedAtUtc);
        var openChallenges = await Phase10Api.QueryAsync(factory, db => db.TwoFactorChallenges.AsNoTracking()
            .CountAsync(challenge => challenge.UserId == user.Id && challenge.ConsumedAtUtc == null));
        Assert.Equal(0, openChallenges);
    }

    [Fact]
    public async Task Challenge_completion_racing_account_deactivation_issues_no_session()
    {
        var victim = await TestUsers.CreateAsync(factory, RbacCatalog.Admin);
        var key = await Phase10Api.AuthenticatorKeyAsync(factory, victim.Id);
        Assert.False(string.IsNullOrWhiteSpace(key));

        var gate = new PauseGate();
        using var host = CreateHostWithPausingLock(gate);

        // Issue the restricted challenge before arming the pause so the login itself is not parked.
        using var client = Phase10Api.NewClient(host);
        var (csrfToken, _) = await Phase10Api.CsrfAsync(client);
        var login = await Phase10Api.LoginAsync(client, victim.Email!, TestUsers.Password);
        Assert.Equal("requiresTwoFactor", login.ChallengeStatus);
        var challenge = login.ChallengeToken!;

        gate.Arm();
        var completionTask = Phase10Api.CompleteLoginAsync(
            client,
            challenge,
            TotpHelper.Compute(key!, DateTimeOffset.UtcNow),
            csrfToken);
        await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));

        // The completion is parked at the per-user application-lock boundary while the account is deactivated
        // through the real status service. Deactivation consumes the open challenge and rotates the access
        // version, so the parked completion must observe a consumed challenge and issue nothing.
        using (var scope = factory.Services.CreateScope())
        {
            var status = scope.ServiceProvider.GetRequiredService<IAccountStatusService>();
            var result = await status.SetActiveAsync(victim.Id, false, CancellationToken.None, actorId: null);
            Assert.True(result.IsSuccess, string.Join(", ", result.Errors.Select(error => error.Code)));
        }

        gate.Release.SetResult();
        var completion = await completionTask;

        Assert.Equal(HttpStatusCode.Unauthorized, completion.Status);
        Assert.Null(completion.AccessToken);
        Assert.Null(completion.RefreshCookie);

        var isActive = await Phase10Api.QueryAsync(factory, db => db.Users.AsNoTracking()
            .Where(user => user.Id == victim.Id)
            .Select(user => user.IsActive)
            .SingleAsync());
        Assert.False(isActive);
        var sessions = await Phase10Api.QueryAsync(factory, db => db.RefreshSessions.AsNoTracking()
            .CountAsync(session => session.UserId == victim.Id));
        Assert.Equal(0, sessions);
        var audit = await Phase10Api.AuditForAsync(factory, victim.Id.ToString());
        Assert.Contains(audit, log => log.Action == AuditActions.AccountDeactivated);
    }

    [Fact]
    public async Task Refresh_racing_account_deactivation_is_rejected_and_leaves_the_token_unrotated()
    {
        var user = await TestUsers.CreateWithoutTwoFactorAsync(factory);
        var gate = new PauseGate();
        using var host = CreateHostWithPausingLock(gate);
        using var client = AuthTestDriver.CreateCookieClient(host);
        var login = await AuthTestDriver.LoginAsync(client, user);

        gate.Arm();
        var refreshTask = AuthTestDriver.SendRefreshAsync(
            host, login.RefreshToken, login.CsrfCookie, login.CsrfToken);
        await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));

        using (var scope = factory.Services.CreateScope())
        {
            var status = scope.ServiceProvider.GetRequiredService<IAccountStatusService>();
            var result = await status.SetActiveAsync(user.Id, false, CancellationToken.None, actorId: null);
            Assert.True(result.IsSuccess, string.Join(", ", result.Errors.Select(error => error.Code)));
        }

        gate.Release.SetResult();
        var refreshed = await refreshTask;

        Assert.Equal(HttpStatusCode.Unauthorized, refreshed.Status);
        // A rejected rotation must never hand back a usable refresh token (the cookie is cleared, not replaced).
        Assert.True(string.IsNullOrEmpty(refreshed.RefreshCookie));

        var sessions = await Phase10Api.QueryAsync(factory, db => db.RefreshSessions.AsNoTracking()
            .Where(session => session.UserId == user.Id)
            .ToListAsync());
        foreach (var session in sessions)
        {
            Assert.NotNull(session.RevokedAtUtc);
        }

        var tokens = await Phase10Api.QueryAsync(factory, db => db.RefreshTokens.AsNoTracking()
            .Where(token => token.UserId == user.Id)
            .ToListAsync());
        Assert.NotEmpty(tokens);
        foreach (var token in tokens)
        {
            Assert.Null(token.ConsumedAtUtc);
            Assert.Null(token.ReplacedById);
        }
    }

    [Fact]
    public async Task Concurrent_failed_re_authentication_serializes_under_the_per_user_lock_and_counts_every_attempt()
    {
        var admin = await TestUsers.CreateAsync(factory, RbacCatalog.Admin);
        var key = await Phase10Api.AuthenticatorKeyAsync(factory, admin.Id);
        Assert.False(string.IsNullOrWhiteSpace(key));

        var gate = new PauseGate();
        using var host = CreateHostWithPausingLock(gate);
        using var loginClient = Phase10Api.NewClient(host);
        var bearer = await Phase10Api.LoginWithTotpAsync(loginClient, admin.Email!, TestUsers.Password, key!);
        using var client = Phase10Api.NewClient(host, handleCookies: false);

        const int attempts = 4;
        gate.Arm(attempts);
        var requests = Enumerable.Range(0, attempts)
            .Select(_ => Task.Run(async () =>
            {
                using var response = await Phase10Api.PostJsonAsync(
                    client,
                    "/api/auth/2fa/setup",
                    new { password = "Not-The-Password1!" },
                    bearer: bearer);
                return response.StatusCode;
            }))
            .ToArray();

        // Every participant pauses immediately before acquiring the per-user lock, so all four have already read
        // the same stale user row. Before the fix the failed re-authentication path never acquired the lock, so
        // this gate would never be entered and the test would fail deterministically. After the fix they serialize
        // through the lock, reload inside it, and every failed attempt is counted.
        await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        gate.Release.SetResult();
        var statuses = await Task.WhenAll(requests);

        Assert.All(statuses, status => Assert.Equal(HttpStatusCode.Unauthorized, status));
        var state = await Phase10Api.QueryAsync(factory, db => db.Users.AsNoTracking()
            .Where(user => user.Id == admin.Id)
            .Select(user => new { user.AccessFailedCount, user.LockoutEnd })
            .SingleAsync());
        Assert.Null(state.LockoutEnd);
        Assert.Equal(attempts, state.AccessFailedCount);
    }

    [Fact]
    public async Task Parallel_failed_re_authentication_reaches_lockout_without_losing_attempts()
    {
        var admin = await TestUsers.CreateAsync(factory, RbacCatalog.Admin);
        var key = await Phase10Api.AuthenticatorKeyAsync(factory, admin.Id);
        Assert.False(string.IsNullOrWhiteSpace(key));

        var maxAttempts = MaxFailedAccessAttempts();
        // Pin the configured lockout contract: exactly the threshold, so a single lost increment leaves the counter
        // below the threshold and no lockout occurs.
        Assert.Equal(5, maxAttempts);
        var participants = maxAttempts;

        var gate = new PauseGate();
        using var host = CreateHostWithPausingLock(gate);
        using var loginClient = Phase10Api.NewClient(host);
        var bearer = await Phase10Api.LoginWithTotpAsync(loginClient, admin.Email!, TestUsers.Password, key!);
        using var client = Phase10Api.NewClient(host, handleCookies: false);

        gate.Arm(participants);
        var requests = Enumerable.Range(0, participants)
            .Select(_ => Task.Run(async () =>
            {
                using var response = await Phase10Api.PostJsonAsync(
                    client,
                    "/api/auth/2fa/setup",
                    new { password = "Not-The-Password1!" },
                    bearer: bearer);
                return response.StatusCode;
            }))
            .ToArray();

        // Every participant pauses immediately before acquiring the per-user lock, so all five have already read the
        // same stale user row. Before the fix the failed re-authentication path never acquired the lock, so this gate
        // would never be entered and the test would fail deterministically.
        await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        gate.Release.SetResult();
        var statuses = await Task.WhenAll(requests);

        Assert.All(statuses, status => Assert.Equal(HttpStatusCode.Unauthorized, status));
        var state = await Phase10Api.QueryAsync(factory, db => db.Users.AsNoTracking()
            .Where(user => user.Id == admin.Id)
            .Select(user => new { user.AccessFailedCount, user.LockoutEnd })
            .SingleAsync());
        Assert.NotNull(state.LockoutEnd);
        Assert.Equal(0, state.AccessFailedCount);
        var audits = await Phase10Api.AuditForAsync(factory, admin.Id.ToString());
        Assert.Contains(audits, log =>
            log.Action == AuditActions.AccountLocked && log.Outcome == AuditOutcomes.Failure);
    }

    private int MaxFailedAccessAttempts()
    {
        using var scope = factory.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<IOptions<IdentityOptions>>()
            .Value.Lockout.MaxFailedAccessAttempts;
    }

    private async Task<Phase10Login> CompleteAsync(ReleaseGate gate, string challengeToken, string code)
    {
        using var client = Phase10Api.NewClient(factory);
        var (csrfToken, _) = await Phase10Api.CsrfAsync(client);
        await gate.WaitAsync();
        return await Phase10Api.CompleteLoginAsync(client, challengeToken, code, csrfToken);
    }

    private WebApplicationFactory<Program> CreateHostWithPausingLock(PauseGate gate) =>
        factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IDatabaseLock>();
                services.AddScoped<IDatabaseLock>(provider => new PausingDatabaseLock(
                    new SqlApplicationLock(provider.GetRequiredService<TaskFlowDbContext>()),
                    gate));
            }));

    /// <summary>Releases a fixed number of coordinated tasks at once so the requests truly overlap.</summary>
    private sealed class ReleaseGate(int participants)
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

    private sealed class PauseGate
    {
        private int _remaining;

        public TaskCompletionSource Entered { get; private set; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Release { get; private set; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Arm(int participants = 1)
        {
            Entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Interlocked.Exchange(ref _remaining, participants);
        }

        public async Task WaitIfArmedAsync(CancellationToken cancellationToken)
        {
            var remaining = Interlocked.Decrement(ref _remaining);
            if (remaining < 0)
            {
                return;
            }

            if (remaining == 0)
            {
                Entered.TrySetResult();
            }

            await Release.Task.WaitAsync(cancellationToken);
        }
    }

    /// <summary>Parks one request inside the per-user lock acquisition so a racing write can commit first.</summary>
    private sealed class PausingDatabaseLock(IDatabaseLock inner, PauseGate gate) : IDatabaseLock
    {
        public async Task AcquireAsync(string resource, CancellationToken cancellationToken)
        {
            await gate.WaitIfArmedAsync(cancellationToken);
            await inner.AcquireAsync(resource, cancellationToken);
        }
    }
}
