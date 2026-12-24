using Microsoft.AspNetCore.Identity;

namespace TaskFlow.Infrastructure.Identity;

public sealed class ApplicationUser : IdentityUser<Guid>
{
    /// <summary>The initial value every account starts with; monotonically incremented on access changes.</summary>
    public const long InitialAccessVersion = 1;

    public const int PendingAuthenticatorKeyMaxLength = 1024;

    /// <summary>How many recent accepted TOTP code digests are remembered for replay rejection.</summary>
    public const int ReplayRingSize = 5;

    /// <summary>Storage width for the digest ring: five 64-character hex digests plus their separators.</summary>
    public const int ReplayRingMaxLength = ReplayRingSize * 64 + ReplayRingSize - 1;

    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAtUtc { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>
    /// Server-controlled access version. It is incremented whenever the user's authorization state changes
    /// (role, permission, grant, project membership, account security) so previously issued access tokens
    /// become stale. It is not a secret, a session id, or a substitute for live permission checks.
    /// </summary>
    public long AccessVersion { get; set; } = InitialAccessVersion;

    /// <summary>
    /// A newly generated authenticator key awaiting ownership confirmation, protected with data protection
    /// before storage. Cleared once the factor is enabled or the pending setup is discarded.
    /// </summary>
    public string? PendingAuthenticatorKey { get; set; }

    public DateTimeOffset? PendingAuthenticatorKeyCreatedAtUtc { get; set; }

    /// <summary>SHA-256 digest of the last accepted TOTP code, used to reject replay across challenges.</summary>
    public byte[]? LastAcceptedTwoFactorCodeHash { get; set; }

    public DateTimeOffset? LastAcceptedTwoFactorCodeAtUtc { get; set; }

    /// <summary>
    /// A bounded ring of the most recent accepted TOTP code digests (SHA-256, hex, newest first,
    /// comma-separated). It is wider than the authenticator provider's +/-2-step tolerance so a code accepted
    /// two steps ago cannot be replayed after a different code was accepted in between.
    /// </summary>
    public string? LastAcceptedTwoFactorCodeHashes { get; set; }

    /// <summary>SHA-256 digest of a single-use emergency-recovery enrollment authorization.</summary>
    public byte[]? TwoFactorRecoveryAuthorizationHash { get; set; }

    public DateTimeOffset? TwoFactorRecoveryAuthorizationExpiresAtUtc { get; set; }
}
