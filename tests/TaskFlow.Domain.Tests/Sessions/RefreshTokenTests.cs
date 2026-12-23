using TaskFlow.Domain.Common;
using TaskFlow.Domain.Sessions;

namespace TaskFlow.Domain.Tests.Sessions;

public class RefreshTokenTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
    private static readonly Guid SessionId = Guid.NewGuid();
    private static readonly Guid UserId = Guid.NewGuid();

    private static RefreshToken CreateValid() =>
        RefreshToken.Create(Guid.NewGuid(), SessionId, UserId, new byte[RefreshToken.HashLength], Now, Now.AddDays(14));

    [Fact]
    public void Create_sets_initial_state()
    {
        var token = CreateValid();

        Assert.Equal(SessionId, token.SessionId);
        Assert.Equal(UserId, token.UserId);
        Assert.Equal(RefreshToken.HashLength, token.TokenHash.Length);
        Assert.Null(token.ConsumedAtUtc);
        Assert.Null(token.RevokedAtUtc);
        Assert.Null(token.ReplacedById);
        Assert.True(token.IsActiveAt(Now));
    }

    [Fact]
    public void Create_rejects_a_hash_of_the_wrong_length()
    {
        var error = Assert.Throws<DomainException>(
            () => RefreshToken.Create(Guid.NewGuid(), SessionId, UserId, new byte[16], Now, Now.AddDays(1)));

        Assert.Equal("refresh_token.hash", error.Code);
    }

    [Fact]
    public void MarkConsumed_sets_consumed_time_and_blocks_a_second_consume()
    {
        var token = CreateValid();

        token.MarkConsumed(Now.AddMinutes(1));

        Assert.True(token.IsConsumed);
        Assert.False(token.IsActiveAt(Now.AddMinutes(1)));
        var error = Assert.Throws<DomainException>(() => token.MarkConsumed(Now.AddMinutes(2)));
        Assert.Equal("refresh_token.not_active", error.Code);
    }

    [Fact]
    public void SetReplacement_allows_only_one_successor()
    {
        var token = CreateValid();

        token.SetReplacement(Guid.NewGuid());
        Assert.NotNull(token.ReplacedById);

        var error = Assert.Throws<DomainException>(() => token.SetReplacement(Guid.NewGuid()));
        Assert.Equal("refresh_token.replaced", error.Code);
    }

    [Fact]
    public void Revoke_is_idempotent_and_distinct_from_consumption()
    {
        var token = CreateValid();

        token.Revoke(Now);
        token.Revoke(Now.AddMinutes(1));

        Assert.True(token.IsRevoked);
        Assert.Equal(Now, token.RevokedAtUtc);
        Assert.False(token.IsConsumed);
    }
}
