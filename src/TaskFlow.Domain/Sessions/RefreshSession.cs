using TaskFlow.Domain.Common;

namespace TaskFlow.Domain.Sessions;

/// <summary>
/// A login session (refresh-token family). Its <see cref="Id"/> is the stable, non-secret session id carried
/// in the access token's <c>sid</c> claim. The absolute expiry belongs to the whole session and rotation
/// never extends it.
/// </summary>
public sealed class RefreshSession
{
    public const int MaxRevocationReasonLength = 64;

    private RefreshSession()
    {
        RevocationReason = null;
    }

    private RefreshSession(
        Guid id,
        Guid userId,
        long accessVersionAtLogin,
        DateTimeOffset createdAtUtc,
        DateTimeOffset expiresAtUtc,
        bool twoFactorVerifiedAtLogin)
    {
        Id = id;
        UserId = userId;
        AccessVersionAtLogin = accessVersionAtLogin;
        CreatedAtUtc = createdAtUtc;
        ExpiresAtUtc = expiresAtUtc;
        TwoFactorVerifiedAtLogin = twoFactorVerifiedAtLogin;
        ConcurrencyStamp = Guid.NewGuid();
    }

    public Guid Id { get; private set; }

    public Guid UserId { get; private set; }

    public long AccessVersionAtLogin { get; private set; }

    /// <summary>
    /// True only when this session was created by completing a successful second-factor challenge. Privileged
    /// accounts require a session with this flag; sessions minted from password-only login do not carry it.
    /// </summary>
    public bool TwoFactorVerifiedAtLogin { get; private set; }

    public DateTimeOffset CreatedAtUtc { get; private set; }

    public DateTimeOffset ExpiresAtUtc { get; private set; }

    public DateTimeOffset? LastRotatedAtUtc { get; private set; }

    public DateTimeOffset? RevokedAtUtc { get; private set; }

    public string? RevocationReason { get; private set; }

    public Guid ConcurrencyStamp { get; private set; }

    public bool IsRevoked => RevokedAtUtc is not null;

    public bool IsExpiredAt(DateTimeOffset nowUtc) => nowUtc >= ExpiresAtUtc;

    public bool IsActiveAt(DateTimeOffset nowUtc) => RevokedAtUtc is null && nowUtc < ExpiresAtUtc;

    public static RefreshSession Create(
        Guid id,
        Guid userId,
        long accessVersionAtLogin,
        DateTimeOffset createdAtUtc,
        DateTimeOffset expiresAtUtc,
        bool twoFactorVerifiedAtLogin = false)
    {
        if (id == Guid.Empty)
        {
            throw new DomainException("session.id", "A session id is required.");
        }
        if (userId == Guid.Empty)
        {
            throw new DomainException("session.user_id", "A user is required.");
        }
        if (accessVersionAtLogin <= 0)
        {
            throw new DomainException("session.access_version", "The access version must be positive.");
        }
        if (expiresAtUtc <= createdAtUtc)
        {
            throw new DomainException("session.expiry", "The session must expire after it was created.");
        }

        return new RefreshSession(
            id,
            userId,
            accessVersionAtLogin,
            createdAtUtc,
            expiresAtUtc,
            twoFactorVerifiedAtLogin);
    }

    public void MarkRotated(DateTimeOffset nowUtc)
    {
        if (IsRevoked)
        {
            throw new DomainException("session.revoked", "A revoked session cannot be rotated.");
        }
        LastRotatedAtUtc = nowUtc;
        ConcurrencyStamp = Guid.NewGuid();
    }

    public void Revoke(string reason, DateTimeOffset nowUtc)
    {
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > MaxRevocationReasonLength)
        {
            throw new DomainException("session.reason", "A revocation reason is required.");
        }
        if (IsRevoked)
        {
            return;
        }

        RevokedAtUtc = nowUtc;
        RevocationReason = reason.Trim();
        ConcurrencyStamp = Guid.NewGuid();
    }
}
