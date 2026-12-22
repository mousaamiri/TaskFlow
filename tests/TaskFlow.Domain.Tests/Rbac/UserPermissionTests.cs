using TaskFlow.Domain.Common;
using TaskFlow.Domain.Rbac;

namespace TaskFlow.Domain.Tests.Rbac;

public class UserPermissionTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly Guid PermissionId = Guid.NewGuid();
    private static readonly Guid GrantedBy = Guid.NewGuid();

    private static UserPermission CreateValid(DateTimeOffset? expiresAt = null) =>
        UserPermission.Create(
            Guid.NewGuid(),
            UserId,
            PermissionId,
            GrantedBy,
            "  Temporary coverage  ",
            Now,
            expiresAt ?? Now.AddHours(1));

    [Fact]
    public void Create_sets_trimmed_reason_and_utc_times()
    {
        var grant = CreateValid();

        Assert.Equal(UserId, grant.UserId);
        Assert.Equal(PermissionId, grant.PermissionId);
        Assert.Equal(GrantedBy, grant.GrantedBy);
        Assert.Equal("Temporary coverage", grant.Reason);
        Assert.Equal(Now, grant.GrantedAtUtc);
        Assert.Equal(TimeSpan.Zero, grant.GrantedAtUtc.Offset);
        Assert.Equal(TimeSpan.Zero, grant.ExpiresAtUtc.Offset);
        Assert.Null(grant.RevokedAtUtc);
        Assert.Null(grant.RevokedBy);
        Assert.False(grant.IsRevoked);
    }

    [Fact]
    public void Create_converts_non_utc_times_to_utc()
    {
        var local = new DateTimeOffset(2026, 1, 2, 5, 34, 5, TimeSpan.FromHours(2.5));

        var grant = UserPermission.Create(
            Guid.NewGuid(),
            UserId,
            PermissionId,
            GrantedBy,
            "reason",
            local,
            local.AddHours(2));

        Assert.Equal(TimeSpan.Zero, grant.GrantedAtUtc.Offset);
        Assert.Equal(local.ToUniversalTime(), grant.GrantedAtUtc);
        Assert.Equal(local.AddHours(2).ToUniversalTime(), grant.ExpiresAtUtc);
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(59, true)]
    [InlineData(60, false)]
    [InlineData(61, false)]
    public void IsActiveAt_honours_half_open_interval(int minutesFromGrant, bool expected)
    {
        var grant = CreateValid(Now.AddMinutes(60));

        Assert.Equal(expected, grant.IsActiveAt(Now.AddMinutes(minutesFromGrant)));
    }

    [Fact]
    public void IsActiveAt_is_false_after_revocation()
    {
        var grant = CreateValid();
        grant.Revoke(GrantedBy, Now.AddMinutes(1));

        Assert.False(grant.IsActiveAt(Now.AddMinutes(2)));
    }

    [Fact]
    public void Create_rejects_empty_ids()
    {
        Assert.Equal(
            "grant.id.empty",
            Assert.Throws<DomainException>(() => UserPermission.Create(
                Guid.Empty, UserId, PermissionId, GrantedBy, "r", Now, Now.AddHours(1))).Code);
        Assert.Equal(
            "grant.user.empty",
            Assert.Throws<DomainException>(() => UserPermission.Create(
                Guid.NewGuid(), Guid.Empty, PermissionId, GrantedBy, "r", Now, Now.AddHours(1))).Code);
        Assert.Equal(
            "grant.permission.empty",
            Assert.Throws<DomainException>(() => UserPermission.Create(
                Guid.NewGuid(), UserId, Guid.Empty, GrantedBy, "r", Now, Now.AddHours(1))).Code);
        Assert.Equal(
            "grant.granted_by.empty",
            Assert.Throws<DomainException>(() => UserPermission.Create(
                Guid.NewGuid(), UserId, PermissionId, Guid.Empty, "r", Now, Now.AddHours(1))).Code);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_rejects_blank_reason(string? reason)
    {
        var ex = Assert.Throws<DomainException>(() => UserPermission.Create(
            Guid.NewGuid(), UserId, PermissionId, GrantedBy, reason, Now, Now.AddHours(1)));

        Assert.Equal("grant.reason.empty", ex.Code);
    }

    [Fact]
    public void Create_rejects_reason_longer_than_limit()
    {
        var ex = Assert.Throws<DomainException>(() => UserPermission.Create(
            Guid.NewGuid(), UserId, PermissionId, GrantedBy, new string('x', UserPermission.MaxReasonLength + 1), Now, Now.AddHours(1)));

        Assert.Equal("grant.reason.too_long", ex.Code);
    }

    [Fact]
    public void Create_rejects_expiry_not_after_grant_time()
    {
        var ex = Assert.Throws<DomainException>(() => UserPermission.Create(
            Guid.NewGuid(), UserId, PermissionId, GrantedBy, "r", Now, Now));

        Assert.Equal("grant.expiry.invalid", ex.Code);
    }

    [Fact]
    public void Revoke_sets_history_fields()
    {
        var grant = CreateValid();
        var revoker = Guid.NewGuid();
        var revokedAt = Now.AddMinutes(10);

        grant.Revoke(revoker, revokedAt);

        Assert.True(grant.IsRevoked);
        Assert.Equal(revoker, grant.RevokedBy);
        Assert.Equal(revokedAt, grant.RevokedAtUtc);
    }

    [Fact]
    public void Revoke_rejects_second_revocation()
    {
        var grant = CreateValid();
        grant.Revoke(GrantedBy, Now.AddMinutes(1));

        var ex = Assert.Throws<DomainException>(() => grant.Revoke(GrantedBy, Now.AddMinutes(2)));

        Assert.Equal("grant.already_revoked", ex.Code);
    }

    [Fact]
    public void Revoke_rejects_empty_actor()
    {
        var grant = CreateValid();

        var ex = Assert.Throws<DomainException>(() => grant.Revoke(Guid.Empty, Now.AddMinutes(1)));

        Assert.Equal("grant.revoked_by.empty", ex.Code);
    }

    [Fact]
    public void Revoke_rejects_time_before_creation()
    {
        var grant = CreateValid();

        var ex = Assert.Throws<DomainException>(() => grant.Revoke(GrantedBy, Now.AddMinutes(-1)));

        Assert.Equal("grant.revocation_before_creation", ex.Code);
    }

    [Fact]
    public void CloseExpired_closes_only_an_expired_open_grant()
    {
        var grant = CreateValid(Now.AddMinutes(30));
        var closer = Guid.NewGuid();

        grant.CloseExpired(Now.AddMinutes(30), closer);

        Assert.True(grant.IsRevoked);
        Assert.Equal(closer, grant.RevokedBy);
        Assert.Equal(Now.AddMinutes(30), grant.RevokedAtUtc);
    }

    [Fact]
    public void CloseExpired_rejects_a_grant_that_has_not_expired()
    {
        var grant = CreateValid(Now.AddMinutes(30));

        var ex = Assert.Throws<DomainException>(() => grant.CloseExpired(Now.AddMinutes(29), GrantedBy));

        Assert.Equal("grant.not_expired", ex.Code);
    }

    [Fact]
    public void CloseExpired_rejects_an_already_closed_grant()
    {
        var grant = CreateValid(Now.AddMinutes(30));
        grant.Revoke(GrantedBy, Now.AddMinutes(1));

        var ex = Assert.Throws<DomainException>(() => grant.CloseExpired(Now.AddMinutes(40), GrantedBy));

        Assert.Equal("grant.already_revoked", ex.Code);
    }

    [Fact]
    public void CloseExpired_rejects_empty_actor()
    {
        var grant = CreateValid(Now.AddMinutes(30));

        var ex = Assert.Throws<DomainException>(() => grant.CloseExpired(Now.AddMinutes(40), Guid.Empty));

        Assert.Equal("grant.closed_by.empty", ex.Code);
    }
}
