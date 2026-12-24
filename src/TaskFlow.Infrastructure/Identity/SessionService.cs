using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Audit;
using TaskFlow.Application.Common;
using TaskFlow.Application.Contracts;
using TaskFlow.Domain.Sessions;
using TaskFlow.Infrastructure.Persistence;
using TaskFlow.Infrastructure.Security;

namespace TaskFlow.Infrastructure.Identity;

/// <summary>
/// Owns refresh-token families and sessions. Every state change runs in a transaction owned by this service
/// (never the MediatR unit-of-work behavior) so a reuse revocation is committed before a 401 is returned.
/// Operations for one user take the per-user application lock first and the per-family lock second, so refresh,
/// logout, logout-all, password reset and deactivation serialize instead of deadlocking.
/// </summary>
internal sealed class SessionService(
    TaskFlowDbContext db,
    ITokenService tokens,
    IUserClaimsProvider claimsProvider,
    IAccessStateReader accessStates,
    IDatabaseLock databaseLock,
    IAccessVersionService accessVersions,
    IAuditLogWriter audit,
    IOptions<RefreshOptions> refreshOptions,
    TimeProvider timeProvider,
    ILogger<SessionService> logger) : ISessionService
{
    private const string ReuseReason = "reuse_detected";
    private const string LogoutReason = "logout";
    private const string LogoutAllReason = "logout_all";

    private static readonly Error SessionUnauthorized =
        Error.Unauthorized("auth.unauthorized", "The session is invalid or has expired.");

    private DateTimeOffset Now => timeProvider.GetUtcNow();

    private TimeSpan FamilyLifetime => TimeSpan.FromDays(refreshOptions.Value.FamilyAbsoluteLifetimeDays);

    public async Task<Result<SessionTokens>> CreateSessionAsync(
        Guid userId,
        long accessVersion,
        IReadOnlyList<string> roles,
        IReadOnlyList<UserClaim> claims,
        bool twoFactorVerified,
        AuditEvent? auditEvent,
        CancellationToken cancellationToken)
    {
        var now = Now;
        var rawToken = RefreshTokenHasher.CreateRawToken();
        if (!RefreshTokenHasher.TryHash(rawToken, out var hash))
        {
            throw new InvalidOperationException("Failed to hash a freshly generated refresh token.");
        }

        var sessionId = Guid.NewGuid();
        var expiresAtUtc = now.Add(FamilyLifetime);
        var session = RefreshSession.Create(
            sessionId, userId, accessVersion, now, expiresAtUtc, twoFactorVerifiedAtLogin: twoFactorVerified);
        var token = RefreshToken.Create(Guid.NewGuid(), sessionId, userId, hash, now, expiresAtUtc);

        // When called from a flow that already owns a transaction (for example completing a 2FA challenge),
        // participate in that ambient transaction instead of opening and committing a nested one.
        var ownTransaction = db.Database.CurrentTransaction is null;
        await using var transaction = ownTransaction
            ? await db.Database.BeginTransactionAsync(cancellationToken)
            : null;
        await databaseLock.AcquireAsync(SessionLocks.User(userId), cancellationToken);

        // Re-read the live account state inside the transaction so the session cannot be created for a stale
        // access version or an account that was disabled between the caller's snapshot and this write. The
        // per-user lock serializes this with deactivation and password reset.
        var state = await accessStates.GetAsync(userId, cancellationToken);
        if (state is null || !state.IsActive || !state.IsEmailConfirmed || state.AccessVersion != accessVersion)
        {
            if (transaction is not null)
            {
                await transaction.RollbackAsync(cancellationToken);
            }
            return SessionUnauthorized;
        }

        db.RefreshSessions.Add(session);
        db.RefreshTokens.Add(token);
        if (auditEvent is not null)
        {
            audit.Add(auditEvent);
        }
        await db.SaveChangesAsync(cancellationToken);

        var accessToken = tokens.Generate(
            new TokenSubject(userId, accessVersion, roles, claims, sessionId));
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
        return new SessionTokens(accessToken, rawToken, expiresAtUtc);
    }

    public async Task<Result<SessionTokens>> RefreshAsync(string rawRefreshToken, CancellationToken cancellationToken)
    {
        if (!RefreshTokenHasher.TryHash(rawRefreshToken, out var hash))
        {
            return SessionUnauthorized;
        }

        var presented = await db.RefreshTokens.AsNoTracking()
            .Where(token => token.TokenHash == hash)
            .Select(token => new { token.Id, token.SessionId, token.UserId })
            .SingleOrDefaultAsync(cancellationToken);
        if (presented is null)
        {
            return SessionUnauthorized;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await databaseLock.AcquireAsync(SessionLocks.User(presented.UserId), cancellationToken);
        await databaseLock.AcquireAsync(SessionLocks.Family(presented.SessionId), cancellationToken);

        var now = Now;
        var tokenRow = await db.RefreshTokens.AsNoTracking()
            .Where(token => token.Id == presented.Id)
            .Select(token => new
            {
                token.Id,
                token.SessionId,
                token.UserId,
                token.ConsumedAtUtc,
                token.RevokedAtUtc,
                token.ExpiresAtUtc,
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (tokenRow is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return SessionUnauthorized;
        }

        var session = await db.RefreshSessions.AsNoTracking()
            .Where(item => item.Id == tokenRow.SessionId)
            .Select(item => new
            {
                item.Id,
                item.UserId,
                item.AccessVersionAtLogin,
                item.TwoFactorVerifiedAtLogin,
                item.RevokedAtUtc,
                item.ExpiresAtUtc,
            })
            .SingleOrDefaultAsync(cancellationToken);

        // State precedence: revoked > expired > consumed. A token that does not belong to the session's owner
        // is treated as unknown rather than trusted for issuance or family revocation.
        if (session is null
            || tokenRow.UserId != session.UserId
            || tokenRow.SessionId != session.Id
            || session.RevokedAtUtc is not null
            || now >= session.ExpiresAtUtc
            || now >= tokenRow.ExpiresAtUtc
            || tokenRow.RevokedAtUtc is not null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return SessionUnauthorized;
        }

        // Validate the live account and access version before reuse detection so a family that was already
        // invalidated by an access change is not reported as reuse.
        var state = await accessStates.GetAsync(session.UserId, cancellationToken);
        if (state is null || !state.IsActive || !state.IsEmailConfirmed
            || state.AccessVersion != session.AccessVersionAtLogin)
        {
            await transaction.RollbackAsync(cancellationToken);
            return SessionUnauthorized;
        }

        // Refresh never creates 2FA proof: a privileged account must present a session that was minted by
        // completing a second-factor challenge, otherwise legacy password-only privileged sessions are rejected.
        if (state.HasPrivilegedRole && !session.TwoFactorVerifiedAtLogin)
        {
            await transaction.RollbackAsync(cancellationToken);
            return SessionUnauthorized;
        }

        if (tokenRow.ConsumedAtUtc is not null)
        {
            return await HandleReuseAsync(transaction, session.Id, session.UserId, tokenRow.Id, now);
        }

        // Conditional single-use consume: exactly one concurrent request can win this row.
        var affected = await db.RefreshTokens
            .Where(token => token.Id == tokenRow.Id
                && token.ConsumedAtUtc == null
                && token.RevokedAtUtc == null
                && token.ExpiresAtUtc > now)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(token => token.ConsumedAtUtc, now)
                    .SetProperty(token => token.ConcurrencyStamp, Guid.NewGuid()),
                cancellationToken);

        if (affected != 1)
        {
            // Lost the race. Re-read the committed state: if the token is now consumed, it is reuse.
            var after = await db.RefreshTokens.AsNoTracking()
                .Where(token => token.Id == tokenRow.Id)
                .Select(token => new { token.ConsumedAtUtc })
                .SingleOrDefaultAsync(cancellationToken);
            if (after is { ConsumedAtUtc: not null })
            {
                return await HandleReuseAsync(transaction, session.Id, session.UserId, tokenRow.Id, now);
            }

            await transaction.RollbackAsync(cancellationToken);
            return SessionUnauthorized;
        }

        var newRawToken = RefreshTokenHasher.CreateRawToken();
        if (!RefreshTokenHasher.TryHash(newRawToken, out var newHash))
        {
            throw new InvalidOperationException("Failed to hash a freshly generated refresh token.");
        }

        var successorId = Guid.NewGuid();
        var successor = RefreshToken.Create(
            successorId, session.Id, session.UserId, newHash, now, session.ExpiresAtUtc);
        db.RefreshTokens.Add(successor);
        await db.SaveChangesAsync(cancellationToken);

        var linked = await db.RefreshTokens
            .Where(token => token.Id == tokenRow.Id && token.ReplacedById == null)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(token => token.ReplacedById, successorId)
                    .SetProperty(token => token.ConcurrencyStamp, Guid.NewGuid()),
                cancellationToken);
        if (linked != 1)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw new InvalidOperationException("Failed to link the rotated refresh token to its successor.");
        }

        var rotated = await db.RefreshSessions
            .Where(item => item.Id == session.Id && item.RevokedAtUtc == null)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(item => item.LastRotatedAtUtc, now)
                    .SetProperty(item => item.ConcurrencyStamp, Guid.NewGuid()),
                cancellationToken);
        if (rotated != 1)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw new InvalidOperationException("Failed to record rotation on the refresh session.");
        }

        // Read the role/claim snapshot, then re-check the access version so a concurrent access change can
        // never produce a token whose claims and version disagree.
        var claims = await claimsProvider.GetApprovedClaimsAsync(session.UserId, cancellationToken);
        var stateAfter = await accessStates.GetAsync(session.UserId, cancellationToken);
        if (stateAfter is null || !stateAfter.IsActive || !stateAfter.IsEmailConfirmed
            || stateAfter.AccessVersion != session.AccessVersionAtLogin)
        {
            await transaction.RollbackAsync(cancellationToken);
            return SessionUnauthorized;
        }

        // Generate the access token before commit so a signing failure rolls the rotation back instead of
        // leaving a persisted successor the client never received.
        var accessToken = tokens.Generate(new TokenSubject(
            session.UserId, session.AccessVersionAtLogin, claims.Roles, claims.Claims, session.Id));
        await transaction.CommitAsync(cancellationToken);
        return new SessionTokens(accessToken, newRawToken, session.ExpiresAtUtc);
    }

    public async Task LogoutAsync(string? rawRefreshToken, CancellationToken cancellationToken)
    {
        if (!RefreshTokenHasher.TryHash(rawRefreshToken, out var hash))
        {
            return;
        }

        var presented = await db.RefreshTokens.AsNoTracking()
            .Where(token => token.TokenHash == hash)
            .Select(token => new { token.SessionId, token.UserId })
            .SingleOrDefaultAsync(cancellationToken);
        if (presented is null)
        {
            return;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await databaseLock.AcquireAsync(SessionLocks.User(presented.UserId), cancellationToken);
        await databaseLock.AcquireAsync(SessionLocks.Family(presented.SessionId), cancellationToken);
        await RevokeFamilyAsync(presented.SessionId, LogoutReason, Now, cancellationToken);
        await transaction.CommitAsync(CancellationToken.None);
    }

    public async Task<Result> LogoutAllAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (userId == Guid.Empty)
        {
            return SessionUnauthorized;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await databaseLock.AcquireAsync(SessionLocks.User(userId), cancellationToken);
        await RevokeAllForUserAsync(userId, LogoutAllReason, cancellationToken);
        await accessVersions.IncrementAsync(userId, cancellationToken);
        audit.Add(new AuditEvent(
            userId, AuditActions.LogoutAll, AuditResourceTypes.User, userId.ToString(), AuditOutcomes.Success));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success();
    }

    public async Task RevokeAllForUserAsync(Guid userId, string reason, CancellationToken cancellationToken)
    {
        await databaseLock.AcquireAsync(SessionLocks.User(userId), cancellationToken);

        var now = Now;
        await db.RefreshSessions
            .Where(session => session.UserId == userId && session.RevokedAtUtc == null)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(session => session.RevokedAtUtc, now)
                    .SetProperty(session => session.RevocationReason, reason)
                    .SetProperty(session => session.ConcurrencyStamp, Guid.NewGuid()),
                cancellationToken);

        await db.RefreshTokens
            .Where(token => token.UserId == userId && token.RevokedAtUtc == null)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(token => token.RevokedAtUtc, now)
                    .SetProperty(token => token.ConcurrencyStamp, Guid.NewGuid()),
                cancellationToken);
    }

    private async Task<Result<SessionTokens>> HandleReuseAsync(
        Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction,
        Guid sessionId,
        Guid userId,
        Guid tokenId,
        DateTimeOffset now)
    {
        await RevokeFamilyAsync(sessionId, ReuseReason, now, CancellationToken.None);
        await transaction.CommitAsync(CancellationToken.None);
        // The revocation is committed first so an audit failure can never nullify it.
        await audit.TryWriteIndependentAsync(
            new AuditEvent(
                userId, AuditActions.RefreshTokenReuseDetected, AuditResourceTypes.Session, sessionId.ToString(), AuditOutcomes.Failure),
            CancellationToken.None);
        logger.LogWarning(
            "Refresh token reuse detected; session family revoked. UserId={UserId} SessionId={SessionId} TokenId={TokenId}",
            userId, sessionId, tokenId);
        return SessionUnauthorized;
    }

    private async Task RevokeFamilyAsync(
        Guid sessionId,
        string reason,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        await db.RefreshSessions
            .Where(session => session.Id == sessionId && session.RevokedAtUtc == null)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(session => session.RevokedAtUtc, now)
                    .SetProperty(session => session.RevocationReason, reason)
                    .SetProperty(session => session.ConcurrencyStamp, Guid.NewGuid()),
                cancellationToken);

        await db.RefreshTokens
            .Where(token => token.SessionId == sessionId && token.RevokedAtUtc == null)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(token => token.RevokedAtUtc, now)
                    .SetProperty(token => token.ConcurrencyStamp, Guid.NewGuid()),
                cancellationToken);
    }
}
