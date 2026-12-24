using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TaskFlow.Application.Abstractions;
using TaskFlow.Infrastructure.Persistence;
using TaskFlow.Infrastructure.Security;

namespace TaskFlow.Infrastructure.Identity;

/// <summary>Counts and duration of a single session-cleanup pass. Contains no identifiers or secrets.</summary>
public sealed record SessionCleanupSummary(
    int SessionsDeleted,
    int TokensDeleted,
    int ChallengesDeleted,
    TimeSpan Duration);

public interface ISessionCleanupService
{
    Task<SessionCleanupSummary> RunOnceAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Removes refresh-token families whose absolute expiry plus the configured retention window lies strictly
/// before <c>now</c>, together with their tokens, and expired two-factor challenges past retention. Active
/// sessions, audit rows and business tables are never touched. Each family is deleted inside its own short
/// transaction under the per-family application lock so a concurrent refresh/logout cannot interleave and a
/// second cleanup pass becomes a no-op.
/// </summary>
internal sealed class SessionCleanupService(
    TaskFlowDbContext db,
    IDatabaseLock databaseLock,
    IOptions<SessionCleanupOptions> options,
    TimeProvider timeProvider,
    ILogger<SessionCleanupService> logger) : ISessionCleanupService
{
    public async Task<SessionCleanupSummary> RunOnceAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;
        if (!settings.Enabled)
        {
            logger.LogInformation("Session cleanup is disabled; no rows were removed.");
            return new SessionCleanupSummary(0, 0, 0, TimeSpan.Zero);
        }

        cancellationToken.ThrowIfCancellationRequested();

        var startedAt = timeProvider.GetUtcNow();
        var retention = TimeSpan.FromDays(settings.RetentionDays);
        var cutoff = startedAt - retention;
        var batchSize = settings.BatchSize;

        var sessionsDeleted = 0;
        var tokensDeleted = 0;
        var challengesDeleted = 0;

        while (!cancellationToken.IsCancellationRequested)
        {
            var sessions = await db.RefreshSessions.AsNoTracking()
                .Where(session => session.ExpiresAtUtc < cutoff)
                .OrderBy(session => session.ExpiresAtUtc)
                .Select(session => new { session.Id, session.UserId })
                .Take(batchSize)
                .ToListAsync(cancellationToken);

            if (sessions.Count == 0)
            {
                break;
            }

            var batchDeleted = 0;
            foreach (var session in sessions)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var sessionId = session.Id;

                await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
                try
                {
                    // Match the session-service lock order (user then family) so cleanup cannot deadlock with a
                    // concurrent logout-all or revocation that holds the user lock.
                    await databaseLock.AcquireAsync(SessionLocks.User(session.UserId), cancellationToken);
                    await databaseLock.AcquireAsync(SessionLocks.Family(sessionId), cancellationToken);

                    var stillEligible = await db.RefreshSessions.AsNoTracking()
                        .AnyAsync(
                            session => session.Id == sessionId && session.ExpiresAtUtc < cutoff,
                            cancellationToken);
                    if (!stillEligible)
                    {
                        await transaction.RollbackAsync(cancellationToken);
                        continue;
                    }

                    // Tokens reference the session with a Restrict/NoAction FK, so they must be removed first.
                    var removedTokens = await db.RefreshTokens
                        .Where(token => token.SessionId == sessionId)
                        .ExecuteDeleteAsync(cancellationToken);
                    var removedSessions = await db.RefreshSessions
                        .Where(session => session.Id == sessionId && session.ExpiresAtUtc < cutoff)
                        .ExecuteDeleteAsync(cancellationToken);

                    await transaction.CommitAsync(cancellationToken);

                    tokensDeleted += removedTokens;
                    sessionsDeleted += removedSessions;
                    batchDeleted += removedSessions;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    await transaction.RollbackAsync(CancellationToken.None);
                    logger.LogError(
                        "Session cleanup failed while removing an expired family: {ExceptionType}: {ExceptionMessage}",
                        ex.GetType().Name,
                        ex.Message);
                    throw;
                }
            }

            // A full batch that another pass already deleted must not stop this pass early; only a short batch
            // with no deletions means the eligible set is exhausted.
            if (batchDeleted == 0 && sessions.Count < batchSize)
            {
                break;
            }
        }

        while (!cancellationToken.IsCancellationRequested)
        {
            var challengeIds = await db.TwoFactorChallenges.AsNoTracking()
                .Where(challenge => challenge.ExpiresAtUtc < cutoff)
                .OrderBy(challenge => challenge.ExpiresAtUtc)
                .Select(challenge => challenge.Id)
                .Take(batchSize)
                .ToListAsync(cancellationToken);

            if (challengeIds.Count == 0)
            {
                break;
            }

            var removedChallenges = await db.TwoFactorChallenges
                .Where(challenge => challengeIds.Contains(challenge.Id))
                .ExecuteDeleteAsync(cancellationToken);
            challengesDeleted += removedChallenges;

            if (removedChallenges == 0 && challengeIds.Count < batchSize)
            {
                break;
            }
        }

        var duration = timeProvider.GetUtcNow() - startedAt;
        logger.LogInformation(
            "Session cleanup removed {SessionsDeleted} sessions, {TokensDeleted} tokens and {ChallengesDeleted} challenges in {DurationMs} ms.",
            sessionsDeleted,
            tokensDeleted,
            challengesDeleted,
            duration.TotalMilliseconds);

        return new SessionCleanupSummary(sessionsDeleted, tokensDeleted, challengesDeleted, duration);
    }
}
