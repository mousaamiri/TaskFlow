using TaskFlow.Application.Common;
using TaskFlow.Application.Contracts;

namespace TaskFlow.Application.Abstractions;

/// <summary>
/// Owns refresh-token families and sessions. Implementations manage their own transactions so a reuse
/// revocation is committed before a 401 is returned and is never rolled back by the MediatR pipeline.
/// </summary>
public interface ISessionService
{
    /// <summary>
    /// Creates a new independent session (family) and its first refresh token, then issues an access token
    /// bound to that session. Re-reads the account state inside the transaction and fails closed if the
    /// access version or account status changed after the caller's snapshot.
    /// </summary>
    Task<Result<SessionTokens>> CreateSessionAsync(
        Guid userId,
        long accessVersion,
        IReadOnlyList<string> roles,
        IReadOnlyList<UserClaim> claims,
        bool twoFactorVerified,
        AuditEvent? auditEvent,
        CancellationToken cancellationToken);

    /// <summary>
    /// Rotates an active refresh token exactly once. Returns a new access token and refresh token, or a
    /// generic unauthorized error. Reuse of a consumed token revokes the whole family before returning.
    /// </summary>
    Task<Result<SessionTokens>> RefreshAsync(string rawRefreshToken, CancellationToken cancellationToken);

    /// <summary>Revokes the session identified by the presented refresh token. Idempotent and never throws on unknown input.</summary>
    Task LogoutAsync(string? rawRefreshToken, CancellationToken cancellationToken);

    /// <summary>Revokes every session of the user and bumps the access version in one transaction.</summary>
    Task<Result> LogoutAllAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Revokes every session of the user inside the caller's active transaction (used by password reset and
    /// account deactivation). Does not open or commit a transaction itself.
    /// </summary>
    Task RevokeAllForUserAsync(Guid userId, string reason, CancellationToken cancellationToken);
}
