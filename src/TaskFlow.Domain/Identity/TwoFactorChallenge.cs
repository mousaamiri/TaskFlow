using TaskFlow.Domain.Common;

namespace TaskFlow.Domain.Identity;

/// <summary>
/// A single-use, time-boxed second-factor challenge. Only the SHA-256 digest of the opaque challenge token
/// is stored; the raw token is returned to the client once. The security-state snapshots bind the challenge
/// to the user's state at issuance so a role, permission or stamp change invalidates it.
/// </summary>
public sealed class TwoFactorChallenge
{
    public const string LoginPurpose = "login_2fa";
    public const string EnrollmentPurpose = "enroll_2fa";
    public const int DefaultMaxAttempts = 5;
    public const int TokenHashLength = 32;
    public const int SecurityStampSnapshotMaxLength = 128;

    private TwoFactorChallenge()
    {
        Purpose = string.Empty;
        TokenHash = [];
        SecurityStampSnapshot = string.Empty;
    }

    private TwoFactorChallenge(
        Guid id,
        Guid userId,
        string purpose,
        byte[] tokenHash,
        DateTimeOffset createdAtUtc,
        DateTimeOffset expiresAtUtc,
        int maxAttempts,
        long accessVersionSnapshot,
        string securityStampSnapshot)
    {
        Id = id;
        UserId = userId;
        Purpose = purpose;
        TokenHash = tokenHash;
        CreatedAtUtc = createdAtUtc;
        ExpiresAtUtc = expiresAtUtc;
        MaxAttempts = maxAttempts;
        AccessVersionSnapshot = accessVersionSnapshot;
        SecurityStampSnapshot = securityStampSnapshot;
        ConcurrencyStamp = Guid.NewGuid();
    }

    public Guid Id { get; private set; }

    public Guid UserId { get; private set; }

    public string Purpose { get; private set; }

    public byte[] TokenHash { get; private set; }

    public DateTimeOffset CreatedAtUtc { get; private set; }

    public DateTimeOffset ExpiresAtUtc { get; private set; }

    public DateTimeOffset? ConsumedAtUtc { get; private set; }

    public int Attempts { get; private set; }

    public int MaxAttempts { get; private set; }

    public long AccessVersionSnapshot { get; private set; }

    public string SecurityStampSnapshot { get; private set; }

    public Guid ConcurrencyStamp { get; private set; }

    public bool IsConsumed => ConsumedAtUtc is not null;

    public bool IsExpiredAt(DateTimeOffset nowUtc) => nowUtc >= ExpiresAtUtc;

    public bool CanAttemptAt(DateTimeOffset nowUtc) =>
        !IsConsumed && !IsExpiredAt(nowUtc) && Attempts < MaxAttempts;

    public static TwoFactorChallenge Create(
        Guid id,
        Guid userId,
        string purpose,
        byte[] tokenHash,
        DateTimeOffset createdAtUtc,
        DateTimeOffset expiresAtUtc,
        int maxAttempts,
        long accessVersionSnapshot,
        string securityStampSnapshot)
    {
        if (id == Guid.Empty)
        {
            throw new DomainException("challenge.id", "A challenge id is required.");
        }
        if (userId == Guid.Empty)
        {
            throw new DomainException("challenge.user_id", "A user is required.");
        }
        if (purpose != LoginPurpose && purpose != EnrollmentPurpose)
        {
            throw new DomainException("challenge.purpose", "The challenge purpose is not supported.");
        }
        if (tokenHash is null || tokenHash.Length != TokenHashLength)
        {
            throw new DomainException("challenge.token_hash", "A SHA-256 token digest is required.");
        }
        if (expiresAtUtc <= createdAtUtc)
        {
            throw new DomainException("challenge.expiry", "The challenge must expire after it was created.");
        }
        if (maxAttempts < 1)
        {
            throw new DomainException("challenge.max_attempts", "At least one attempt is required.");
        }
        if (accessVersionSnapshot <= 0)
        {
            throw new DomainException("challenge.access_version", "The access version must be positive.");
        }
        if (string.IsNullOrWhiteSpace(securityStampSnapshot) ||
            securityStampSnapshot.Length > SecurityStampSnapshotMaxLength)
        {
            throw new DomainException("challenge.security_stamp", "A security stamp snapshot is required.");
        }

        return new TwoFactorChallenge(
            id,
            userId,
            purpose,
            tokenHash,
            createdAtUtc,
            expiresAtUtc,
            maxAttempts,
            accessVersionSnapshot,
            securityStampSnapshot);
    }

    public void RegisterFailedAttempt()
    {
        if (IsConsumed)
        {
            throw new DomainException("challenge.consumed", "A consumed challenge cannot be attempted.");
        }

        if (Attempts >= MaxAttempts)
        {
            throw new DomainException(
                "challenge.attempts_exhausted",
                "The challenge attempt limit has been reached.");
        }

        Attempts++;
        ConcurrencyStamp = Guid.NewGuid();
    }

    public void Consume(DateTimeOffset nowUtc)
    {
        if (IsConsumed)
        {
            throw new DomainException("challenge.consumed", "The challenge is already consumed.");
        }

        ConsumedAtUtc = nowUtc;
        ConcurrencyStamp = Guid.NewGuid();
    }

    /// <summary>
    /// Rebinds the challenge to a security stamp produced by the challenge's own enrollment step (the
    /// authenticator key is generated with the standard Identity reset, which rotates the stamp). It must only
    /// be called while the caller still holds the challenge's per-user lock and has just validated the old stamp.
    /// </summary>
    public void RefreshSecurityStampSnapshot(string securityStampSnapshot)
    {
        if (string.IsNullOrWhiteSpace(securityStampSnapshot)
            || securityStampSnapshot.Length > SecurityStampSnapshotMaxLength)
        {
            throw new DomainException("challenge.security_stamp", "A security stamp snapshot is required.");
        }

        SecurityStampSnapshot = securityStampSnapshot;
        ConcurrencyStamp = Guid.NewGuid();
    }
}
