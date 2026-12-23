using TaskFlow.Domain.Common;

namespace TaskFlow.Domain.Sessions;

/// <summary>
/// One rotating member of a <see cref="RefreshSession"/> family. Only the SHA-256 digest of the opaque
/// token is stored. A token is consumed exactly once during rotation; <see cref="ConsumedAtUtc"/> is kept
/// distinct from <see cref="RevokedAtUtc"/> and expiry so reuse detection can tell a legitimate successor
/// from an explicit revocation.
/// </summary>
public sealed class RefreshToken
{
    public const int HashLength = 32;

    private RefreshToken()
    {
        TokenHash = [];
    }

    private RefreshToken(
        Guid id,
        Guid sessionId,
        Guid userId,
        byte[] tokenHash,
        DateTimeOffset createdAtUtc,
        DateTimeOffset expiresAtUtc)
    {
        Id = id;
        SessionId = sessionId;
        UserId = userId;
        TokenHash = tokenHash;
        CreatedAtUtc = createdAtUtc;
        ExpiresAtUtc = expiresAtUtc;
        ConcurrencyStamp = Guid.NewGuid();
    }

    public Guid Id { get; private set; }

    public Guid SessionId { get; private set; }

    public Guid UserId { get; private set; }

    public byte[] TokenHash { get; private set; }

    public DateTimeOffset CreatedAtUtc { get; private set; }

    public DateTimeOffset ExpiresAtUtc { get; private set; }

    public DateTimeOffset? ConsumedAtUtc { get; private set; }

    public DateTimeOffset? RevokedAtUtc { get; private set; }

    public Guid? ReplacedById { get; private set; }

    public Guid ConcurrencyStamp { get; private set; }

    public bool IsConsumed => ConsumedAtUtc is not null;

    public bool IsRevoked => RevokedAtUtc is not null;

    public bool IsExpiredAt(DateTimeOffset nowUtc) => nowUtc >= ExpiresAtUtc;

    public bool IsActiveAt(DateTimeOffset nowUtc) =>
        ConsumedAtUtc is null && RevokedAtUtc is null && nowUtc < ExpiresAtUtc;

    public static RefreshToken Create(
        Guid id,
        Guid sessionId,
        Guid userId,
        byte[] tokenHash,
        DateTimeOffset createdAtUtc,
        DateTimeOffset expiresAtUtc)
    {
        if (id == Guid.Empty)
        {
            throw new DomainException("refresh_token.id", "A token id is required.");
        }
        if (sessionId == Guid.Empty)
        {
            throw new DomainException("refresh_token.session_id", "A session is required.");
        }
        if (userId == Guid.Empty)
        {
            throw new DomainException("refresh_token.user_id", "A user is required.");
        }
        if (tokenHash is null || tokenHash.Length != HashLength)
        {
            throw new DomainException("refresh_token.hash", "A SHA-256 token digest is required.");
        }
        if (expiresAtUtc <= createdAtUtc)
        {
            throw new DomainException("refresh_token.expiry", "The token must expire after it was created.");
        }

        return new RefreshToken(id, sessionId, userId, tokenHash, createdAtUtc, expiresAtUtc);
    }

    public void MarkConsumed(DateTimeOffset nowUtc)
    {
        if (!IsActiveAt(nowUtc))
        {
            throw new DomainException("refresh_token.not_active", "Only an active token can be consumed.");
        }

        ConsumedAtUtc = nowUtc;
        ConcurrencyStamp = Guid.NewGuid();
    }

    public void SetReplacement(Guid replacementId)
    {
        if (ReplacedById is not null)
        {
            throw new DomainException("refresh_token.replaced", "A token can only be replaced once.");
        }
        if (replacementId == Guid.Empty)
        {
            throw new DomainException("refresh_token.replacement", "A replacement token is required.");
        }

        ReplacedById = replacementId;
        ConcurrencyStamp = Guid.NewGuid();
    }

    public void Revoke(DateTimeOffset nowUtc)
    {
        if (IsRevoked)
        {
            return;
        }

        RevokedAtUtc = nowUtc;
        ConcurrencyStamp = Guid.NewGuid();
    }
}
