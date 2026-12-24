using TaskFlow.Domain.Common;
using TaskFlow.Domain.Sessions;

namespace TaskFlow.Domain.Tests.Sessions;

public class RefreshSessionTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
    private static readonly Guid UserId = Guid.NewGuid();

    private static RefreshSession CreateValid() =>
        RefreshSession.Create(Guid.NewGuid(), UserId, 1, Now, Now.AddDays(14));

    [Fact]
    public void Create_sets_utc_times_and_initial_state()
    {
        var session = CreateValid();

        Assert.Equal(UserId, session.UserId);
        Assert.Equal(1, session.AccessVersionAtLogin);
        Assert.Equal(Now, session.CreatedAtUtc);
        Assert.Equal(Now.AddDays(14), session.ExpiresAtUtc);
        Assert.Null(session.LastRotatedAtUtc);
        Assert.Null(session.RevokedAtUtc);
        Assert.Null(session.RevocationReason);
        Assert.False(session.IsRevoked);
        Assert.True(session.IsActiveAt(Now));
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    public void Create_rejects_non_positive_access_version(long version)
    {
        var error = Assert.Throws<DomainException>(
            () => RefreshSession.Create(Guid.NewGuid(), UserId, version, Now, Now.AddDays(1)));

        Assert.Equal("session.access_version", error.Code);
    }

    [Fact]
    public void Create_rejects_expiry_not_after_creation()
    {
        var error = Assert.Throws<DomainException>(
            () => RefreshSession.Create(Guid.NewGuid(), UserId, 1, Now, Now));

        Assert.Equal("session.expiry", error.Code);
    }

    [Fact]
    public void MarkRotated_updates_last_rotated_and_does_not_extend_expiry()
    {
        var session = CreateValid();
        var expires = session.ExpiresAtUtc;

        session.MarkRotated(Now.AddMinutes(5));

        Assert.Equal(Now.AddMinutes(5), session.LastRotatedAtUtc);
        Assert.Equal(expires, session.ExpiresAtUtc);
    }

    [Fact]
    public void MarkRotated_rejects_a_revoked_session()
    {
        var session = CreateValid();
        session.Revoke("logout", Now);

        var error = Assert.Throws<DomainException>(() => session.MarkRotated(Now.AddMinutes(1)));

        Assert.Equal("session.revoked", error.Code);
    }

    [Fact]
    public void Revoke_records_reason_once_and_is_idempotent()
    {
        var session = CreateValid();

        session.Revoke("  reuse_detected  ", Now);
        session.Revoke("logout", Now.AddMinutes(1));

        Assert.True(session.IsRevoked);
        Assert.Equal(Now, session.RevokedAtUtc);
        Assert.Equal("reuse_detected", session.RevocationReason);
        Assert.False(session.IsActiveAt(Now));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Revoke_rejects_a_blank_reason(string reason)
    {
        var session = CreateValid();

        var error = Assert.Throws<DomainException>(() => session.Revoke(reason, Now));

        Assert.Equal("session.reason", error.Code);
    }

    [Fact]
    public void IsExpiredAt_uses_the_absolute_boundary()
    {
        var session = CreateValid();

        Assert.False(session.IsExpiredAt(Now.AddDays(14).AddTicks(-1)));
        Assert.True(session.IsExpiredAt(Now.AddDays(14)));
    }

    [Fact]
    public void Create_defaults_two_factor_verification_to_false()
    {
        var session = CreateValid();

        Assert.False(session.TwoFactorVerifiedAtLogin);
    }

    [Fact]
    public void Create_records_two_factor_verification_when_requested()
    {
        var session = RefreshSession.Create(Guid.NewGuid(), UserId, 1, Now, Now.AddDays(14), twoFactorVerifiedAtLogin: true);

        Assert.True(session.TwoFactorVerifiedAtLogin);
    }
}
