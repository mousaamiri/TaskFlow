using TaskFlow.Application.Auth;

namespace TaskFlow.Application.Tests;

public sealed class AuthValidatorTests
{
    private const string Code = "auth.invalid_request";

    private static void AssertInvalid(FluentValidation.Results.ValidationResult result)
    {
        Assert.False(result.IsValid);
        foreach (var failure in result.Errors)
        {
            Assert.Equal(Code, failure.ErrorCode);
        }
    }

    [Theory]
    [InlineData("invalid", "Sam", 12, false)]
    [InlineData("sam@example.com", " ", 12, false)]
    [InlineData("sam@example.com", "Sam", 11, false)]
    [InlineData("sam@example.com", "Sam", 12, true)]
    public void Checks_registration_shape(string email, string name, int length, bool expected)
    {
        var command = new Register { Email = email, DisplayName = name, Password = new string('x', length) };
        var result = new RegisterValidator().Validate(command);

        Assert.Equal(expected, result.IsValid);
        if (!expected)
        {
            AssertInvalid(result);
        }
    }

    [Fact]
    public void Rejects_missing_or_oversized_tokens()
    {
        const string email = "sam@example.com";

        AssertInvalid(new ConfirmEmailValidator().Validate(new ConfirmEmail { Email = email, Token = " " }));
        AssertInvalid(new ResetPasswordValidator().Validate(new ResetPassword
        {
            Email = email,
            Token = new string('x', 4097),
            NewPassword = "Strong!Password1",
        }));
    }

    [Fact]
    public void Accepts_valid_account_requests()
    {
        const string email = "sam@example.com";

        Assert.True(new RegisterValidator().Validate(new Register
        {
            Email = email,
            DisplayName = "Sam",
            Department = "Engineering",
            Password = "Strong!Password1",
        }).IsValid);
        Assert.True(new LoginValidator().Validate(new Login { Email = email, Password = "Strong!Password1" }).IsValid);
        Assert.True(new ConfirmEmailValidator().Validate(new ConfirmEmail { Email = email, Token = "token" }).IsValid);
        Assert.True(new ResendConfirmationValidator().Validate(new ResendConfirmation { Email = email }).IsValid);
        Assert.True(new ForgotPasswordValidator().Validate(new ForgotPassword { Email = email }).IsValid);
        Assert.True(new ResetPasswordValidator().Validate(new ResetPassword
        {
            Email = email,
            Token = "token",
            NewPassword = "Strong!Password1",
        }).IsValid);
    }

    [Fact]
    public void Rejects_missing_password_and_oversized_department()
    {
        AssertInvalid(new LoginValidator().Validate(new Login { Email = "sam@example.com", Password = " " }));
        AssertInvalid(new RegisterValidator().Validate(new Register
        {
            Email = "sam@example.com",
            DisplayName = "Sam",
            Department = new string('d', 101),
            Password = "Strong!Password1",
        }));
        AssertInvalid(new ResetPasswordValidator().Validate(new ResetPassword
        {
            Email = "sam@example.com",
            Token = "token",
            NewPassword = new string('x', 11),
        }));
    }
}
