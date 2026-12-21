using TaskFlow.Application.Auth;

namespace TaskFlow.Application.Tests;

public sealed class AuthValidatorTests
{
    private readonly AuthValidator validator = new();

    [Theory]
    [InlineData("invalid", "Sam", 12, false)]
    [InlineData("sam@example.com", " ", 12, false)]
    [InlineData("sam@example.com", "Sam", 11, false)]
    [InlineData("sam@example.com", "Sam", 12, true)]
    public void Checks_registration_shape(string email, string name, int length, bool expected)
    {
        var command = new Register { Email = email, DisplayName = name, Password = new string('x', length) };
        Assert.Equal(expected, validator.Validate(command).IsValid);
    }

    [Fact]
    public void Rejects_missing_or_oversized_tokens()
    {
        const string email = "sam@example.com";
        Assert.False(validator.Validate(new ConfirmEmail { Email = email, Token = " " }).IsValid);
        Assert.False(validator.Validate(new ResetPassword
        {
            Email = email,
            Token = new string('x', 4097),
            NewPassword = "Strong!Password1",
        }).IsValid);
    }
}
