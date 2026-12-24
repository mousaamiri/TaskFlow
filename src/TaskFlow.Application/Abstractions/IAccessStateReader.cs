namespace TaskFlow.Application.Abstractions;

/// <summary>
/// Minimal, live view of an account's authentication-relevant state used to validate token freshness.
/// Only the fields required to accept or reject an access token are projected; no secrets or full identity
/// records are loaded.
/// </summary>
public sealed record UserAccessState(
    Guid UserId,
    long AccessVersion,
    bool IsActive,
    bool IsEmailConfirmed,
    bool HasPrivilegedRole);

/// <summary>
/// Combined live view of an account and its session used to validate a protected request in one query.
/// </summary>
public sealed record UserSessionAccessState(
    Guid UserId,
    long AccessVersion,
    bool IsActive,
    bool IsEmailConfirmed,
    Guid SessionId,
    Guid SessionUserId,
    long SessionAccessVersionAtLogin,
    bool SessionRevoked,
    DateTimeOffset SessionExpiresAtUtc,
    bool SessionTwoFactorVerified,
    bool HasPrivilegedRole);

/// <summary>
/// Reads the current authoritative access state for one user on every protected request. It must never be
/// cached across requests because its whole purpose is to observe access changes immediately.
/// </summary>
public interface IAccessStateReader
{
    Task<UserAccessState?> GetAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Reads the account state together with the session identified by <paramref name="sessionId"/> in a
    /// single lightweight projection. Returns null when the user or session does not exist.
    /// </summary>
    Task<UserSessionAccessState?> GetWithSessionAsync(
        Guid userId,
        Guid sessionId,
        CancellationToken cancellationToken);
}
