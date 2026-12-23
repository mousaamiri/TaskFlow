using Microsoft.AspNetCore.Identity;

namespace TaskFlow.Infrastructure.Identity;

public sealed class ApplicationUser : IdentityUser<Guid>
{
    /// <summary>The initial value every account starts with; monotonically incremented on access changes.</summary>
    public const long InitialAccessVersion = 1;

    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAtUtc { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>
    /// Server-controlled access version. It is incremented whenever the user's authorization state changes
    /// (role, permission, grant, project membership, account security) so previously issued access tokens
    /// become stale. It is not a secret, a session id, or a substitute for live permission checks.
    /// </summary>
    public long AccessVersion { get; set; } = InitialAccessVersion;
}
