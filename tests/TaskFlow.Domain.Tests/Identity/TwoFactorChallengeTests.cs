using TaskFlow.Domain.Common;
using TaskFlow.Domain.Identity;

namespace TaskFlow.Domain.Tests.Identity;

public class TwoFactorChallengeTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly byte[] TokenHash = new byte[TwoFactorChallenge.TokenHashLength];

    private static TwoFactorChallenge CreateValid(int maxAttempts = TwoFactorChallenge.DefaultMaxAttempts) =>
        TwoFactorChallenge.Create(
            Guid.NewGuid(),
            UserId,
            TwoFactorChallenge.LoginPurpose,
            TokenHash,
            Now,
            Now.AddMinutes(5),
            maxAttempts,
            1,
            "stamp-1");

    [Fact]
    public void Create_sets_initial_state()
    {
        var challenge = CreateValid();

        Assert.Equal(UserId, challenge.UserId);
        Assert.Equal(TwoFactorChallenge.LoginPurpose, challenge.Purpose);
        Assert.Equal(TwoFactorChallenge.TokenHashLength, challenge.TokenHash.Length);
        Assert.Equal(Now, challenge.CreatedAtUtc);
        Assert.Equal(Now.AddMinutes(5), challenge.ExpiresAtUtc);
        Assert.Null(challenge.ConsumedAtUtc);
        Assert.Equal(0, challenge.Attempts);
        Assert.Equal(TwoFactorChallenge.DefaultMaxAttempts, challenge.MaxAttempts);
        Assert.Equal(1, challenge.AccessVersionSnapshot);
        Assert.Equal("stamp-1", challenge.SecurityStampSnapshot);
        Assert.NotEqual(Guid.Empty, challenge.ConcurrencyStamp);
        Assert.False(challenge.IsConsumed);
    }

    [Fact]
    public void Create_accepts_the_enrollment_purpose()
    {
        var challenge = TwoFactorChallenge.Create(
            Guid.NewGuid(),
            UserId,
            TwoFactorChallenge.EnrollmentPurpose,
            TokenHash,
            Now,
            Now.AddMinutes(5),
            1,
            1,
            "stamp-1");

        Assert.Equal(TwoFactorChallenge.EnrollmentPurpose, challenge.Purpose);
    }

    [Theory]
    [InlineData("")]
    [InlineData("reset_password")]
    public void Create_rejects_an_unsupported_purpose(string purpose)
    {
        var error = Assert.Throws<DomainException>(
            () => TwoFactorChallenge.Create(
                Guid.NewGuid(),
                UserId,
                purpose,
                TokenHash,
                Now,
                Now.AddMinutes(5),
                1,
                1,
                "stamp-1"));

        Assert.Equal("challenge.purpose", error.Code);
    }

    [Fact]
    public void Create_rejects_a_token_hash_of_the_wrong_length()
    {
        var error = Assert.Throws<DomainException>(
            () => TwoFactorChallenge.Create(
                Guid.NewGuid(),
                UserId,
                TwoFactorChallenge.LoginPurpose,
                new byte[16],
                Now,
                Now.AddMinutes(5),
                1,
                1,
                "stamp-1"));

        Assert.Equal("challenge.token_hash", error.Code);
    }

    [Fact]
    public void Create_rejects_expiry_not_after_creation()
    {
        var error = Assert.Throws<DomainException>(
            () => TwoFactorChallenge.Create(
                Guid.NewGuid(),
                UserId,
                TwoFactorChallenge.LoginPurpose,
                TokenHash,
                Now,
                Now,
                1,
                1,
                "stamp-1"));

        Assert.Equal("challenge.expiry", error.Code);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Create_rejects_non_positive_max_attempts(int maxAttempts)
    {
        var error = Assert.Throws<DomainException>(() => CreateValid(maxAttempts));

        Assert.Equal("challenge.max_attempts", error.Code);
    }

    [Fact]
    public void Create_rejects_a_non_positive_access_version_snapshot()
    {
        var error = Assert.Throws<DomainException>(
            () => TwoFactorChallenge.Create(
                Guid.NewGuid(),
                UserId,
                TwoFactorChallenge.LoginPurpose,
                TokenHash,
                Now,
                Now.AddMinutes(5),
                1,
                0,
                "stamp-1"));

        Assert.Equal("challenge.access_version", error.Code);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_rejects_a_blank_security_stamp(string stamp)
    {
        var error = Assert.Throws<DomainException>(
            () => TwoFactorChallenge.Create(
                Guid.NewGuid(),
                UserId,
                TwoFactorChallenge.LoginPurpose,
                TokenHash,
                Now,
                Now.AddMinutes(5),
                1,
                1,
                stamp));

        Assert.Equal("challenge.security_stamp", error.Code);
    }

    [Fact]
    public void Create_rejects_an_over_length_security_stamp()
    {
        var error = Assert.Throws<DomainException>(
            () => TwoFactorChallenge.Create(
                Guid.NewGuid(),
                UserId,
                TwoFactorChallenge.LoginPurpose,
                TokenHash,
                Now,
                Now.AddMinutes(5),
                1,
                1,
                new string('s', TwoFactorChallenge.SecurityStampSnapshotMaxLength + 1)));

        Assert.Equal("challenge.security_stamp", error.Code);
    }

    [Fact]
    public void CanAttemptAt_uses_the_expiry_boundary_and_attempt_limit()
    {
        var challenge = CreateValid(maxAttempts: 1);

        Assert.True(challenge.CanAttemptAt(Now.AddMinutes(5).AddTicks(-1)));
        Assert.False(challenge.CanAttemptAt(Now.AddMinutes(5)));
    }

    [Fact]
    public void CanAttemptAt_is_false_once_attempts_reach_the_limit()
    {
        var challenge = CreateValid(maxAttempts: 1);

        challenge.RegisterFailedAttempt();

        Assert.False(challenge.CanAttemptAt(Now));
    }

    [Fact]
    public void RegisterFailedAttempt_increments_attempts_and_rotates_the_concurrency_stamp()
    {
        var challenge = CreateValid();
        var stamp = challenge.ConcurrencyStamp;

        challenge.RegisterFailedAttempt();

        Assert.Equal(1, challenge.Attempts);
        Assert.NotEqual(stamp, challenge.ConcurrencyStamp);
    }

    [Fact]
    public void RegisterFailedAttempt_rejects_a_consumed_challenge()
    {
        var challenge = CreateValid();
        challenge.Consume(Now.AddMinutes(1));

        var error = Assert.Throws<DomainException>(() => challenge.RegisterFailedAttempt());

        Assert.Equal("challenge.consumed", error.Code);
    }

    [Fact]
    public void Consume_sets_consumed_time_and_rejects_a_second_consume()
    {
        var challenge = CreateValid();

        challenge.Consume(Now.AddMinutes(1));

        Assert.True(challenge.IsConsumed);
        Assert.Equal(Now.AddMinutes(1), challenge.ConsumedAtUtc);
        Assert.False(challenge.CanAttemptAt(Now.AddMinutes(1)));
        var error = Assert.Throws<DomainException>(() => challenge.Consume(Now.AddMinutes(2)));
        Assert.Equal("challenge.consumed", error.Code);
    }
}
