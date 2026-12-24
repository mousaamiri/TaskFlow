using TaskFlow.Application.Auth;

namespace TaskFlow.Application.Tests.Auth;

public sealed class TwoFactorValidatorTests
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

    [Fact]
    public void Accepts_valid_input_for_every_validator()
    {
        var userId = Guid.NewGuid();

        Assert.True(new CompleteTwoFactorLoginValidator()
            .Validate(new CompleteTwoFactorLogin { ChallengeToken = "challenge", Code = "123456" }).IsValid);
        Assert.True(new BeginTwoFactorEnrollmentValidator()
            .Validate(new BeginTwoFactorEnrollment { ChallengeToken = "challenge", RecoveryAuthorization = "authorization" }).IsValid);
        Assert.True(new BeginTwoFactorEnrollmentValidator()
            .Validate(new BeginTwoFactorEnrollment { ChallengeToken = "challenge" }).IsValid);
        Assert.True(new ConfirmTwoFactorEnrollmentValidator()
            .Validate(new ConfirmTwoFactorEnrollment { ChallengeToken = "challenge", Code = "123456" }).IsValid);
        Assert.True(new BeginTwoFactorSetupValidator()
            .Validate(new BeginTwoFactorSetup { UserId = userId, Password = "Strong!Password1" }).IsValid);
        Assert.True(new ConfirmTwoFactorSetupValidator()
            .Validate(new ConfirmTwoFactorSetup { UserId = userId, Password = "Strong!Password1", Code = "123456" }).IsValid);
        Assert.True(new RegenerateRecoveryCodesValidator()
            .Validate(new RegenerateRecoveryCodes { UserId = userId, Password = "Strong!Password1" }).IsValid);
        Assert.True(new DisableTwoFactorValidator()
            .Validate(new DisableTwoFactor { UserId = userId, Password = "Strong!Password1", Code = "123456" }).IsValid);
    }

    [Fact]
    public void Rejects_blank_fields_with_the_stable_code()
    {
        var userId = Guid.NewGuid();

        AssertInvalid(new CompleteTwoFactorLoginValidator()
            .Validate(new CompleteTwoFactorLogin { ChallengeToken = " ", Code = "123456" }));
        AssertInvalid(new CompleteTwoFactorLoginValidator()
            .Validate(new CompleteTwoFactorLogin { ChallengeToken = "challenge", Code = " " }));
        AssertInvalid(new BeginTwoFactorEnrollmentValidator()
            .Validate(new BeginTwoFactorEnrollment { ChallengeToken = " " }));
        AssertInvalid(new ConfirmTwoFactorEnrollmentValidator()
            .Validate(new ConfirmTwoFactorEnrollment { ChallengeToken = "challenge", Code = " " }));
        AssertInvalid(new BeginTwoFactorSetupValidator()
            .Validate(new BeginTwoFactorSetup { UserId = userId, Password = " " }));
        AssertInvalid(new ConfirmTwoFactorSetupValidator()
            .Validate(new ConfirmTwoFactorSetup { UserId = userId, Password = "Strong!Password1", Code = " " }));
        AssertInvalid(new RegenerateRecoveryCodesValidator()
            .Validate(new RegenerateRecoveryCodes { UserId = userId, Password = " " }));
        AssertInvalid(new DisableTwoFactorValidator()
            .Validate(new DisableTwoFactor { UserId = userId, Password = "Strong!Password1", Code = " " }));
    }

    [Fact]
    public void Rejects_oversized_fields_with_the_stable_code()
    {
        var userId = Guid.NewGuid();

        AssertInvalid(new CompleteTwoFactorLoginValidator()
            .Validate(new CompleteTwoFactorLogin { ChallengeToken = new string('c', 257), Code = "123456" }));
        AssertInvalid(new CompleteTwoFactorLoginValidator()
            .Validate(new CompleteTwoFactorLogin { ChallengeToken = "challenge", Code = new string('1', 65) }));
        AssertInvalid(new BeginTwoFactorEnrollmentValidator()
            .Validate(new BeginTwoFactorEnrollment { ChallengeToken = "challenge", RecoveryAuthorization = new string('r', 257) }));
        AssertInvalid(new ConfirmTwoFactorEnrollmentValidator()
            .Validate(new ConfirmTwoFactorEnrollment { ChallengeToken = new string('c', 257), Code = "123456" }));
        AssertInvalid(new BeginTwoFactorSetupValidator()
            .Validate(new BeginTwoFactorSetup { UserId = userId, Password = new string('p', 257) }));
        AssertInvalid(new ConfirmTwoFactorSetupValidator()
            .Validate(new ConfirmTwoFactorSetup { UserId = userId, Password = "Strong!Password1", Code = new string('1', 65) }));
        AssertInvalid(new RegenerateRecoveryCodesValidator()
            .Validate(new RegenerateRecoveryCodes { UserId = userId, Password = new string('p', 257) }));
        AssertInvalid(new DisableTwoFactorValidator()
            .Validate(new DisableTwoFactor { UserId = userId, Password = "Strong!Password1", Code = new string('1', 65) }));
    }
}
