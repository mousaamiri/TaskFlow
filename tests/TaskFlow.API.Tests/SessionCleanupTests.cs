using System.Security.Cryptography;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TaskFlow.API.Tests.Infrastructure;
using TaskFlow.Application.Abstractions;
using TaskFlow.Domain.Audit;
using TaskFlow.Domain.Identity;
using TaskFlow.Domain.Sessions;
using TaskFlow.Infrastructure.Identity;
using TaskFlow.Infrastructure.Persistence;
using TaskFlow.Infrastructure.Security;

namespace TaskFlow.API.Tests;

/// <summary>
/// Exercises the real session-cleanup job against SQL Server: retention boundaries, token cascading, batch
/// processing, idempotency, concurrency, cancellation, disabled mode, audit preservation and the hosted
/// service schedule. Assertions are scoped to the session ids each test creates because the SQL test database
/// is shared across the collection.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class SessionCleanupTests(TaskFlowApiFactory factory)
{
    [Fact]
    public async Task Active_session_is_preserved()
    {
        var user = await TestUsers.CreateAsync(factory);
        var now = DateTimeOffset.UtcNow;
        var seeded = await SeedSessionAsync(user.Id, now.AddDays(-1), now.AddDays(10));

        await RunCleanupAsync(DefaultOptions(), now);

        Assert.True(await SessionExistsAsync(seeded.SessionId));
        Assert.Equal(1, await TokenCountAsync(seeded.SessionId));
    }

    [Fact]
    public async Task Expired_session_within_retention_is_preserved()
    {
        var user = await TestUsers.CreateAsync(factory);
        var now = DateTimeOffset.UtcNow;
        var seeded = await SeedSessionAsync(user.Id, now.AddDays(-40), now.AddDays(-10));

        await RunCleanupAsync(DefaultOptions(), now);

        Assert.True(await SessionExistsAsync(seeded.SessionId));
        Assert.Equal(1, await TokenCountAsync(seeded.SessionId));
    }

    [Fact]
    public async Task Expired_session_beyond_retention_is_deleted_with_its_tokens()
    {
        var user = await TestUsers.CreateAsync(factory);
        var now = DateTimeOffset.UtcNow;
        var seeded = await SeedSessionAsync(user.Id, now.AddDays(-45), now.AddDays(-31), tokenCount: 2);

        var summary = await RunCleanupAsync(DefaultOptions(), now);

        Assert.False(await SessionExistsAsync(seeded.SessionId));
        Assert.Equal(0, await TokenCountAsync(seeded.SessionId));
        Assert.True(summary.SessionsDeleted >= 1);
        Assert.True(summary.TokensDeleted >= 2);
    }

    [Fact]
    public async Task Expiry_exactly_at_the_retention_boundary_is_preserved_but_one_tick_earlier_is_deleted()
    {
        var user = await TestUsers.CreateAsync(factory);
        var now = DateTimeOffset.UtcNow;
        var cutoff = now.AddDays(-30);
        var atBoundary = await SeedSessionAsync(user.Id, now.AddDays(-40), cutoff);
        var oneTickEarlier = await SeedSessionAsync(
            user.Id,
            now.AddDays(-40),
            cutoff - TimeSpan.FromTicks(1));

        await RunCleanupAsync(DefaultOptions(), now);

        Assert.True(await SessionExistsAsync(atBoundary.SessionId));
        Assert.False(await SessionExistsAsync(oneTickEarlier.SessionId));
    }

    [Fact]
    public async Task Revoked_session_is_kept_until_absolute_expiry_plus_retention_then_deleted()
    {
        var user = await TestUsers.CreateAsync(factory);
        var now = DateTimeOffset.UtcNow;
        var revokedWithinRetention = await SeedSessionAsync(
            user.Id,
            now.AddDays(-40),
            now.AddDays(-10),
            revoked: true);
        var revokedBeyondRetention = await SeedSessionAsync(
            user.Id,
            now.AddDays(-45),
            now.AddDays(-31),
            revoked: true);

        await RunCleanupAsync(DefaultOptions(), now);

        Assert.True(await SessionExistsAsync(revokedWithinRetention.SessionId));
        Assert.False(await SessionExistsAsync(revokedBeyondRetention.SessionId));
    }

    [Fact]
    public async Task Rotated_tokens_of_an_active_family_are_preserved()
    {
        var user = await TestUsers.CreateAsync(factory);
        var now = DateTimeOffset.UtcNow;
        var version = await TestUsers.GetAccessVersionAsync(factory, user.Id);
        var sessionId = Guid.NewGuid();
        var consumedTokenId = Guid.NewGuid();
        var successorTokenId = Guid.NewGuid();

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
            db.RefreshSessions.Add(RefreshSession.Create(
                sessionId, user.Id, version, now.AddDays(-1), now.AddDays(10)));

            var consumed = RefreshToken.Create(
                consumedTokenId,
                sessionId,
                user.Id,
                RandomNumberGenerator.GetBytes(RefreshToken.HashLength),
                now.AddDays(-1),
                now.AddDays(10));
            consumed.MarkConsumed(now.AddHours(-1));
            consumed.SetReplacement(successorTokenId);
            db.RefreshTokens.Add(consumed);
            db.RefreshTokens.Add(RefreshToken.Create(
                successorTokenId,
                sessionId,
                user.Id,
                RandomNumberGenerator.GetBytes(RefreshToken.HashLength),
                now,
                now.AddDays(10)));
            await db.SaveChangesAsync();
        }

        await RunCleanupAsync(DefaultOptions(), now);

        Assert.True(await SessionExistsAsync(sessionId));
        Assert.Equal(2, await TokenCountAsync(sessionId));
    }

    [Fact]
    public async Task Batch_processing_deletes_every_eligible_session_across_batches()
    {
        var user = await TestUsers.CreateAsync(factory);
        var now = DateTimeOffset.UtcNow;
        await RunCleanupAsync(DefaultOptions(), now);

        var sessionIds = new List<Guid>();
        for (var index = 0; index < 5; index++)
        {
            var seeded = await SeedSessionAsync(user.Id, now.AddDays(-45), now.AddDays(-31));
            sessionIds.Add(seeded.SessionId);
        }

        var summary = await RunCleanupAsync(DefaultOptions(batchSize: 2), now);

        Assert.Equal(5, summary.SessionsDeleted);
        foreach (var sessionId in sessionIds)
        {
            Assert.False(await SessionExistsAsync(sessionId));
        }
    }

    [Fact]
    public async Task Second_run_is_idempotent_and_deletes_nothing()
    {
        var user = await TestUsers.CreateAsync(factory);
        var now = DateTimeOffset.UtcNow;
        await RunCleanupAsync(DefaultOptions(), now);
        await SeedSessionAsync(user.Id, now.AddDays(-45), now.AddDays(-31));

        var first = await RunCleanupAsync(DefaultOptions(), now);
        Assert.True(first.SessionsDeleted >= 1);

        var second = await RunCleanupAsync(DefaultOptions(), now);
        Assert.Equal(0, second.SessionsDeleted);
        Assert.Equal(0, second.TokensDeleted);
        Assert.Equal(0, second.ChallengesDeleted);
    }

    [Fact]
    public async Task Concurrent_runs_delete_each_eligible_session_exactly_once()
    {
        var user = await TestUsers.CreateAsync(factory);
        var now = DateTimeOffset.UtcNow;
        await RunCleanupAsync(DefaultOptions(), now);

        var sessionIds = new List<Guid>();
        for (var index = 0; index < 4; index++)
        {
            var seeded = await SeedSessionAsync(user.Id, now.AddDays(-45), now.AddDays(-31));
            sessionIds.Add(seeded.SessionId);
        }

        var options = DefaultOptions();
        using var scopeA = factory.Services.CreateScope();
        using var scopeB = factory.Services.CreateScope();
        var serviceA = BuildCleanupService(scopeA, options, now);
        var serviceB = BuildCleanupService(scopeB, options, now);

        var results = await Task.WhenAll(
            serviceA.RunOnceAsync(CancellationToken.None),
            serviceB.RunOnceAsync(CancellationToken.None));

        Assert.Equal(sessionIds.Count, results.Sum(result => result.SessionsDeleted));
        foreach (var sessionId in sessionIds)
        {
            Assert.False(await SessionExistsAsync(sessionId));
        }
    }

    [Fact]
    public async Task Cancelled_token_deletes_nothing()
    {
        var user = await TestUsers.CreateAsync(factory);
        var now = DateTimeOffset.UtcNow;
        var seeded = await SeedSessionAsync(user.Id, now.AddDays(-45), now.AddDays(-31));

        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => RunCleanupAsync(DefaultOptions(), now, cts.Token));

        Assert.True(await SessionExistsAsync(seeded.SessionId));
    }

    [Fact]
    public async Task Disabled_mode_returns_zeros_and_deletes_nothing()
    {
        var user = await TestUsers.CreateAsync(factory);
        var now = DateTimeOffset.UtcNow;
        var seeded = await SeedSessionAsync(user.Id, now.AddDays(-45), now.AddDays(-31));
        var options = new SessionCleanupOptions
        {
            Enabled = false,
            RetentionDays = 30,
            IntervalHours = 24,
            BatchSize = 500,
        };

        var summary = await RunCleanupAsync(options, now);

        Assert.Equal(0, summary.SessionsDeleted);
        Assert.Equal(0, summary.TokensDeleted);
        Assert.Equal(0, summary.ChallengesDeleted);
        Assert.Equal(TimeSpan.Zero, summary.Duration);
        Assert.True(await SessionExistsAsync(seeded.SessionId));
    }

    [Fact]
    public async Task Audit_log_rows_are_never_deleted()
    {
        var user = await TestUsers.CreateAsync(factory);
        var now = DateTimeOffset.UtcNow;

        long auditId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
            var audit = AuditLog.Create(
                null,
                "test.cleanup",
                "Session",
                Guid.NewGuid().ToString(),
                "success",
                now.AddDays(-100),
                "session-cleanup-test");
            db.AuditLogs.Add(audit);
            await db.SaveChangesAsync();
            auditId = audit.Id;
        }

        await SeedSessionAsync(user.Id, now.AddDays(-45), now.AddDays(-31));

        await RunCleanupAsync(DefaultOptions(), now);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
            Assert.True(await db.AuditLogs.AsNoTracking().AnyAsync(entry => entry.Id == auditId));
        }
    }

    [Fact]
    public void Validator_rejects_out_of_range_configuration()
    {
        var validator = new SessionCleanupOptionsValidator();

        Assert.True(validator.Validate(null, new SessionCleanupOptions { RetentionDays = -1 }).Failed);
        Assert.True(validator.Validate(null, new SessionCleanupOptions { IntervalHours = 0 }).Failed);
        Assert.True(validator.Validate(null, new SessionCleanupOptions { BatchSize = 0 }).Failed);
        Assert.True(validator.Validate(null, new SessionCleanupOptions()).Succeeded);
    }

    [Fact]
    public async Task Hosted_service_is_registered_and_completes_its_immediate_run()
    {
        // A distant clock keeps the immediate pass from matching any rows in the shared database.
        var clock = new MutableTimeProvider(new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero));
        using var host = factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(clock);
                services.Configure<SessionCleanupOptions>(options =>
                {
                    options.Enabled = true;
                    options.IntervalHours = 1;
                    options.RetentionDays = 30;
                    options.BatchSize = 100;
                });
            }));

        var hostedServices = host.Services.GetRequiredService<IEnumerable<IHostedService>>();
        var cleanup = Assert.Single(hostedServices.OfType<SessionCleanupHostedService>());

        // WebApplicationFactory starts the host when Services is first resolved, so the registered service has
        // already begun its immediate first run. MutableTimeProvider does not override CreateTimer, so
        // Task.Delay(TimeSpan, TimeProvider, ct) uses a real timer and advancing the clock cannot trigger the
        // scheduled second run within the test window; we therefore assert the immediate run only.
        clock.Advance(TimeSpan.FromHours(1));
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (cleanup.CompletedRuns < 1 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10);
        }

        Assert.True(cleanup.CompletedRuns >= 1);

        await cleanup.StopAsync(CancellationToken.None);
    }

    [Fact]
    public void Validator_rejects_configuration_above_upper_bounds()
    {
        var validator = new SessionCleanupOptionsValidator();

        Assert.True(validator.Validate(
            null,
            new SessionCleanupOptions { BatchSize = SessionCleanupOptionsValidator.MaxBatchSize + 1 }).Failed);
        Assert.True(validator.Validate(
            null,
            new SessionCleanupOptions { RetentionDays = SessionCleanupOptionsValidator.MaxRetentionDays + 1 }).Failed);
        Assert.True(validator.Validate(
            null,
            new SessionCleanupOptions { IntervalHours = SessionCleanupOptionsValidator.MaxIntervalHours + 1 }).Failed);

        Assert.True(validator.Validate(null, new SessionCleanupOptions
        {
            RetentionDays = SessionCleanupOptionsValidator.MaxRetentionDays,
            IntervalHours = SessionCleanupOptionsValidator.MaxIntervalHours,
            BatchSize = SessionCleanupOptionsValidator.MaxBatchSize,
        }).Succeeded);
    }

    [Fact]
    public async Task Challenge_exactly_at_the_retention_boundary_is_preserved_but_one_tick_earlier_is_deleted()
    {
        var user = await TestUsers.CreateAsync(factory);
        var now = DateTimeOffset.UtcNow;
        var cutoff = now.AddDays(-30);
        var atBoundary = await SeedChallengeAsync(user.Id, now.AddDays(-40), cutoff);
        var oneTickEarlier = await SeedChallengeAsync(user.Id, now.AddDays(-40), cutoff - TimeSpan.FromTicks(1));

        var summary = await RunCleanupAsync(DefaultOptions(), now);

        Assert.True(await ChallengeExistsAsync(atBoundary));
        Assert.False(await ChallengeExistsAsync(oneTickEarlier));
        Assert.True(summary.ChallengesDeleted >= 1);
    }

    [Fact]
    public async Task Concurrent_refresh_during_cleanup_does_not_resurrect_the_expired_family()
    {
        var user = await TestUsers.CreateAsync(factory);
        var now = DateTimeOffset.UtcNow;
        var version = await TestUsers.GetAccessVersionAsync(factory, user.Id);
        var sessionId = Guid.NewGuid();
        var tokenId = Guid.NewGuid();
        var rawToken = RefreshTokenHasher.CreateRawToken();
        Assert.True(RefreshTokenHasher.TryHash(rawToken, out var tokenHash));

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
            db.RefreshSessions.Add(RefreshSession.Create(
                sessionId, user.Id, version, now.AddDays(-45), now.AddDays(-31)));
            db.RefreshTokens.Add(RefreshToken.Create(
                tokenId, sessionId, user.Id, tokenHash, now.AddDays(-45), now.AddDays(-31)));
            await db.SaveChangesAsync();
        }

        using var cleanupScope = factory.Services.CreateScope();
        using var sessionScope = factory.Services.CreateScope();
        var cleanup = BuildCleanupService(cleanupScope, DefaultOptions(), now);
        var sessions = sessionScope.ServiceProvider.GetRequiredService<ISessionService>();

        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cleanupTask = Task.Run(async () =>
        {
            await gate.Task;
            return await cleanup.RunOnceAsync(CancellationToken.None);
        });
        var refreshTask = Task.Run(async () =>
        {
            await gate.Task;
            return await sessions.RefreshAsync(rawToken, CancellationToken.None);
        });
        gate.SetResult();

        var summary = await cleanupTask;
        var refresh = await refreshTask;

        Assert.False(refresh.IsSuccess);
        Assert.Equal(0, await TokenCountAsync(sessionId));
        Assert.False(await SessionExistsAsync(sessionId));
        Assert.True(summary.SessionsDeleted >= 1);
    }

    [Fact]
    public async Task Concurrent_logout_during_cleanup_does_not_break_the_expired_family()
    {
        var user = await TestUsers.CreateAsync(factory);
        var now = DateTimeOffset.UtcNow;
        var version = await TestUsers.GetAccessVersionAsync(factory, user.Id);
        var sessionId = Guid.NewGuid();
        var tokenId = Guid.NewGuid();
        var rawToken = RefreshTokenHasher.CreateRawToken();
        Assert.True(RefreshTokenHasher.TryHash(rawToken, out var tokenHash));

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
            db.RefreshSessions.Add(RefreshSession.Create(
                sessionId, user.Id, version, now.AddDays(-45), now.AddDays(-31)));
            db.RefreshTokens.Add(RefreshToken.Create(
                tokenId, sessionId, user.Id, tokenHash, now.AddDays(-45), now.AddDays(-31)));
            await db.SaveChangesAsync();
        }

        using var cleanupScope = factory.Services.CreateScope();
        using var sessionScope = factory.Services.CreateScope();
        var cleanup = BuildCleanupService(cleanupScope, DefaultOptions(), now);
        var sessions = sessionScope.ServiceProvider.GetRequiredService<ISessionService>();

        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cleanupTask = Task.Run(async () =>
        {
            await gate.Task;
            return await cleanup.RunOnceAsync(CancellationToken.None);
        });
        var logoutTask = Task.Run(async () =>
        {
            await gate.Task;
            await sessions.LogoutAsync(rawToken, CancellationToken.None);
        });
        gate.SetResult();

        var summary = await cleanupTask;
        await logoutTask;

        Assert.Equal(0, await TokenCountAsync(sessionId));
        Assert.False(await SessionExistsAsync(sessionId));
        Assert.True(summary.SessionsDeleted >= 1);
    }

    [Fact]
    public async Task Cleanup_rolls_back_on_a_real_database_failure_and_recovers_on_the_next_run()
    {
        var user = await TestUsers.CreateAsync(factory);
        var now = DateTimeOffset.UtcNow;
        var (sessionId, _) = await SeedSessionAsync(user.Id, now.AddDays(-45), now.AddDays(-31), tokenCount: 2);
        var triggerName = $"TR_Test_CleanupFailure_{Guid.NewGuid():N}";

        // A real database-side failure on the *second* delete (the session row, after the tokens were already
        // deleted in the same transaction): the trigger throws inside the cleanup transaction, so the whole
        // multi-statement family delete must roll back intact, restoring the tokens that were already removed.
        await ExecuteSqlAsync($"""
            CREATE TRIGGER [{triggerName}] ON [RefreshSessions] AFTER DELETE AS
            BEGIN
                IF EXISTS (SELECT 1 FROM deleted WHERE [Id] = '{sessionId}')
                    THROW 51001, 'Injected cleanup failure.', 1;
            END;
            """);
        try
        {
            var failure = await Assert.ThrowsAnyAsync<Exception>(() => RunCleanupAsync(DefaultOptions(), now));
            AssertSqlError(failure, 51001, "Injected cleanup failure.");
            Assert.True(await SessionExistsAsync(sessionId));
            Assert.Equal(2, await TokenCountAsync(sessionId));
        }
        finally
        {
            await ExecuteSqlAsync($"DROP TRIGGER IF EXISTS [{triggerName}];");
        }

        // Once the fault is gone the same pass completes and removes the family.
        var summary = await RunCleanupAsync(DefaultOptions(), now);
        Assert.False(await SessionExistsAsync(sessionId));
        Assert.Equal(0, await TokenCountAsync(sessionId));
        Assert.True(summary.SessionsDeleted >= 1);
    }

    private static void AssertSqlError(Exception exception, int number, string messageFragment)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is SqlException sql)
            {
                Assert.Equal(number, sql.Number);
                Assert.Contains(messageFragment, sql.Message, StringComparison.Ordinal);
                return;
            }
        }

        Assert.Fail($"Expected a SqlException {number} in the exception chain, got {exception.GetType().Name}: {exception.Message}");
    }

    private async Task ExecuteSqlAsync(string sql)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        await db.Database.ExecuteSqlRawAsync(sql);
    }

    private static SessionCleanupOptions DefaultOptions(int batchSize = 500) => new()
    {
        Enabled = true,
        RetentionDays = 30,
        IntervalHours = 24,
        BatchSize = batchSize,
    };

    private async Task<SessionCleanupSummary> RunCleanupAsync(
        SessionCleanupOptions options,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        using var scope = factory.Services.CreateScope();
        var service = BuildCleanupService(scope, options, now);
        return await service.RunOnceAsync(cancellationToken);
    }

    private static SessionCleanupService BuildCleanupService(
        IServiceScope scope,
        SessionCleanupOptions options,
        DateTimeOffset now)
    {
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        var databaseLock = scope.ServiceProvider.GetRequiredService<IDatabaseLock>();
        return new SessionCleanupService(
            db,
            databaseLock,
            Options.Create(options),
            new MutableTimeProvider(now),
            NullLogger<SessionCleanupService>.Instance);
    }

    private async Task<(Guid SessionId, List<Guid> TokenIds)> SeedSessionAsync(
        Guid userId,
        DateTimeOffset createdAtUtc,
        DateTimeOffset expiresAtUtc,
        int tokenCount = 1,
        bool revoked = false)
    {
        var version = await TestUsers.GetAccessVersionAsync(factory, userId);
        var sessionId = Guid.NewGuid();
        var tokenIds = new List<Guid>();

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();

        var session = RefreshSession.Create(sessionId, userId, version, createdAtUtc, expiresAtUtc);
        if (revoked)
        {
            session.Revoke("reuse_detected", createdAtUtc);
        }

        db.RefreshSessions.Add(session);
        for (var index = 0; index < tokenCount; index++)
        {
            var tokenId = Guid.NewGuid();
            tokenIds.Add(tokenId);
            db.RefreshTokens.Add(RefreshToken.Create(
                tokenId,
                sessionId,
                userId,
                RandomNumberGenerator.GetBytes(RefreshToken.HashLength),
                createdAtUtc,
                expiresAtUtc));
        }

        await db.SaveChangesAsync();
        return (sessionId, tokenIds);
    }

    private async Task<bool> SessionExistsAsync(Guid sessionId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        return await db.RefreshSessions.AsNoTracking().AnyAsync(session => session.Id == sessionId);
    }

    private async Task<int> TokenCountAsync(Guid sessionId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        return await db.RefreshTokens.AsNoTracking().CountAsync(token => token.SessionId == sessionId);
    }

    private async Task<Guid> SeedChallengeAsync(
        Guid userId,
        DateTimeOffset createdAtUtc,
        DateTimeOffset expiresAtUtc)
    {
        var version = await TestUsers.GetAccessVersionAsync(factory, userId);
        var challengeId = Guid.NewGuid();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        db.TwoFactorChallenges.Add(TwoFactorChallenge.Create(
            challengeId,
            userId,
            TwoFactorChallenge.LoginPurpose,
            RandomNumberGenerator.GetBytes(TwoFactorChallenge.TokenHashLength),
            createdAtUtc,
            expiresAtUtc,
            TwoFactorChallenge.DefaultMaxAttempts,
            version,
            "stamp"));
        await db.SaveChangesAsync();
        return challengeId;
    }

    private async Task<bool> ChallengeExistsAsync(Guid challengeId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        return await db.TwoFactorChallenges.AsNoTracking().AnyAsync(challenge => challenge.Id == challengeId);
    }
}
