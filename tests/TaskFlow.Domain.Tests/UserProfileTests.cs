using TaskFlow.Domain.Common;
using TaskFlow.Domain.Users;

namespace TaskFlow.Domain.Tests;

public sealed class UserProfileTests
{
    [Fact]
    public void Normalizes_profile_without_changing_owner()
    {
        var id = Guid.NewGuid();
        var profile = UserProfile.Create(id, " Alex ", "  ");
        Assert.Equal(id, profile.UserId);
        Assert.Equal("Alex", profile.DisplayName);
        Assert.Null(profile.Department);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(101, 0)]
    [InlineData(1, 101)]
    public void Rejects_invalid_lengths(int name, int department) =>
        Assert.Throws<DomainException>(() => UserProfile.Create(Guid.NewGuid(), new string('a', name), new string('b', department)));

    [Fact]
    public void Requires_owner() =>
        Assert.Throws<DomainException>(() => UserProfile.Create(Guid.Empty, "Alex", null));
}
