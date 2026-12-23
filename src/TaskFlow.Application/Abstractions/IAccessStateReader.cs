namespace TaskFlow.Application.Abstractions;

/// <summary>
/// Minimal, live view of an account's authentication-relevant state used to validate token freshness.
/// Only the fields required to accept or reject an access token are projected; no secrets or full identity
/// records are loaded.
/// </summary>
public sealed record UserAccessState(Guid UserId, long AccessVersion, bool IsActive, bool IsEmailConfirmed);

/// <summary>
/// Reads the current authoritative access state for one user on every protected request. It must never be
/// cached across requests because its whole purpose is to observe access changes immediately.
/// </summary>
public interface IAccessStateReader
{
    Task<UserAccessState?> GetAsync(Guid userId, CancellationToken cancellationToken);
}
