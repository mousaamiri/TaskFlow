using TaskFlow.Domain.Common;

namespace TaskFlow.Domain.Rbac;

/// <summary>
/// A positive, time-limited exceptional grant of one business permission to one user. History is preserved:
/// rows are closed (revoked or expired) but never deleted.
/// </summary>
public sealed class UserPermission
{
    public const int MaxReasonLength = 500;

    // Required by EF Core.
    private UserPermission()
    {
        Reason = null!;
    }

    private UserPermission(
        Guid id,
        Guid userId,
        Guid permissionId,
        Guid grantedBy,
        string reason,
        DateTimeOffset grantedAtUtc,
        DateTimeOffset expiresAtUtc)
    {
        Id = id;
        UserId = userId;
        PermissionId = permissionId;
        GrantedBy = grantedBy;
        Reason = reason;
        GrantedAtUtc = grantedAtUtc;
        ExpiresAtUtc = expiresAtUtc;
    }

    public Guid Id { get; private set; }

    public Guid UserId { get; private set; }

    public Guid PermissionId { get; private set; }

    public Guid GrantedBy { get; private set; }

    public string Reason { get; private set; }

    public DateTimeOffset GrantedAtUtc { get; private set; }

    public DateTimeOffset ExpiresAtUtc { get; private set; }

    public DateTimeOffset? RevokedAtUtc { get; private set; }

    public Guid? RevokedBy { get; private set; }

    public bool IsRevoked => RevokedAtUtc is not null;

    /// <summary>
    /// A grant is effective only while it is open, has started and has not reached its expiry instant.
    /// Equality at expiry is denied.
    /// </summary>
    public bool IsActiveAt(DateTimeOffset nowUtc) =>
        RevokedAtUtc is null && GrantedAtUtc <= nowUtc && nowUtc < ExpiresAtUtc;

    public static UserPermission Create(
        Guid id,
        Guid userId,
        Guid permissionId,
        Guid grantedBy,
        string? reason,
        DateTimeOffset grantedAtUtc,
        DateTimeOffset expiresAtUtc)
    {
        if (id == Guid.Empty)
        {
            throw new DomainException("grant.id.empty", "Grant id must not be empty.");
        }

        if (userId == Guid.Empty)
        {
            throw new DomainException("grant.user.empty", "Target user must not be empty.");
        }

        if (permissionId == Guid.Empty)
        {
            throw new DomainException("grant.permission.empty", "Permission must not be empty.");
        }

        if (grantedBy == Guid.Empty)
        {
            throw new DomainException("grant.granted_by.empty", "Granting actor must not be empty.");
        }

        var trimmedReason = reason?.Trim();
        if (string.IsNullOrEmpty(trimmedReason))
        {
            throw new DomainException("grant.reason.empty", "A reason is required for an exceptional grant.");
        }

        if (trimmedReason.Length > MaxReasonLength)
        {
            throw new DomainException(
                "grant.reason.too_long",
                $"Grant reason must not exceed {MaxReasonLength} characters.");
        }

        var grantedUtc = grantedAtUtc.ToUniversalTime();
        var expiresUtc = expiresAtUtc.ToUniversalTime();
        if (expiresUtc <= grantedUtc)
        {
            throw new DomainException("grant.expiry.invalid", "Grant expiry must be after the grant time.");
        }

        return new UserPermission(id, userId, permissionId, grantedBy, trimmedReason, grantedUtc, expiresUtc);
    }

    public void Revoke(Guid revokedBy, DateTimeOffset revokedAtUtc)
    {
        if (RevokedAtUtc is not null)
        {
            throw new DomainException("grant.already_revoked", "The grant is already closed.");
        }

        if (revokedBy == Guid.Empty)
        {
            throw new DomainException("grant.revoked_by.empty", "Revoking actor must not be empty.");
        }

        var revokedUtc = revokedAtUtc.ToUniversalTime();
        if (revokedUtc < GrantedAtUtc)
        {
            throw new DomainException("grant.revocation_before_creation", "Revocation cannot predate the grant.");
        }

        RevokedBy = revokedBy;
        RevokedAtUtc = revokedUtc;
    }

    /// <summary>
    /// Closes an expired but still-open predecessor so a replacement grant can be inserted without violating
    /// the single-open-grant unique index.
    /// </summary>
    public void CloseExpired(DateTimeOffset closedAtUtc, Guid closedBy)
    {
        if (RevokedAtUtc is not null)
        {
            throw new DomainException("grant.already_revoked", "The grant is already closed.");
        }

        if (closedBy == Guid.Empty)
        {
            throw new DomainException("grant.closed_by.empty", "Closing actor must not be empty.");
        }

        var closedUtc = closedAtUtc.ToUniversalTime();
        if (closedUtc < ExpiresAtUtc)
        {
            throw new DomainException("grant.not_expired", "Only an expired grant can be closed as expired.");
        }

        RevokedBy = closedBy;
        RevokedAtUtc = closedUtc;
    }
}
