using Moq;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Auth;
using TaskFlow.Application.Common;
using TaskFlow.Application.Contracts;

namespace TaskFlow.Application.Tests;

public sealed class AuthHandlerTests
{
    private readonly Mock<IAccountService> _accounts = new(MockBehavior.Strict);
    private readonly Mock<ISessionService> _sessions = new(MockBehavior.Strict);
    private readonly Mock<ITwoFactorService> _twoFactor = new(MockBehavior.Strict);

    private AuthHandler CreateSut() => new(_accounts.Object, _sessions.Object, _twoFactor.Object);

    [Fact]
    public async Task Register_delegates_to_the_account_service()
    {
        var request = new Register { Email = "sam@example.com", DisplayName = "Sam", Password = "Strong!Password1" };
        _accounts
            .Setup(accounts => accounts.RegisterAsync(request, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success());

        var response = await CreateSut().Handle(request, CancellationToken.None);

        Assert.True(response.IsSuccess);
        _accounts.Verify(accounts => accounts.RegisterAsync(request, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Login_delegates_to_the_account_service_and_propagates_denial()
    {
        var request = new Login { Email = "sam@example.com", Password = "Strong!Password1" };
        _accounts
            .Setup(accounts => accounts.LoginAsync(request, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<LoginOutcome>.Failure([Error.Unauthorized("auth.denied", "Invalid credentials.")]));

        var response = await CreateSut().Handle(request, CancellationToken.None);

        Assert.False(response.IsSuccess);
        Assert.Equal("auth.denied", response.Error!.Code);
        Assert.Equal(ErrorType.Unauthorized, response.Error.Type);
    }

    [Fact]
    public async Task Login_propagates_the_issued_access_token()
    {
        var request = new Login { Email = "sam@example.com", Password = "Strong!Password1" };
        var token = new SessionTokens(
            new AccessToken("header.payload.signature", DateTimeOffset.UtcNow.AddMinutes(10)),
            "refresh-token-value",
            DateTimeOffset.UtcNow.AddDays(14));
        _accounts
            .Setup(accounts => accounts.LoginAsync(request, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<LoginOutcome>.Success(new AuthenticatedLogin(token)));

        var response = await CreateSut().Handle(request, CancellationToken.None);

        Assert.True(response.IsSuccess);
        var authenticated = Assert.IsType<AuthenticatedLogin>(response.Value);
        Assert.Equal(token, authenticated.Session);
        _accounts.Verify(accounts => accounts.LoginAsync(request, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Login_propagates_a_two_factor_challenge()
    {
        var request = new Login { Email = "sam@example.com", Password = "Strong!Password1" };
        var expiresAt = DateTimeOffset.UtcNow.AddMinutes(5);
        _accounts
            .Setup(accounts => accounts.LoginAsync(request, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<LoginOutcome>.Success(
                new TwoFactorChallengeIssued("challenge-token", expiresAt, EnrollmentRequired: true)));

        var response = await CreateSut().Handle(request, CancellationToken.None);

        Assert.True(response.IsSuccess);
        var challenge = Assert.IsType<TwoFactorChallengeIssued>(response.Value);
        Assert.Equal("challenge-token", challenge.ChallengeToken);
        Assert.Equal(expiresAt, challenge.ExpiresAtUtc);
        Assert.True(challenge.EnrollmentRequired);
    }

    [Fact]
    public async Task Every_account_command_delegates_to_the_account_service()
    {
        const string email = "sam@example.com";
        var confirm = new ConfirmEmail { Email = email, Token = "token" };
        var resend = new ResendConfirmation { Email = email };
        var forgot = new ForgotPassword { Email = email };
        var reset = new ResetPassword { Email = email, Token = "token", NewPassword = "Strong!Password1" };
        _accounts.Setup(accounts => accounts.ConfirmAsync(confirm, It.IsAny<CancellationToken>())).ReturnsAsync(Result.Success());
        _accounts.Setup(accounts => accounts.ResendAsync(resend, It.IsAny<CancellationToken>())).ReturnsAsync(Result.Success());
        _accounts.Setup(accounts => accounts.ForgotAsync(forgot, It.IsAny<CancellationToken>())).ReturnsAsync(Result.Success());
        _accounts.Setup(accounts => accounts.ResetAsync(reset, It.IsAny<CancellationToken>())).ReturnsAsync(Result.Success());

        var sut = CreateSut();

        Assert.True((await sut.Handle(confirm, CancellationToken.None)).IsSuccess);
        Assert.True((await sut.Handle(resend, CancellationToken.None)).IsSuccess);
        Assert.True((await sut.Handle(forgot, CancellationToken.None)).IsSuccess);
        Assert.True((await sut.Handle(reset, CancellationToken.None)).IsSuccess);
        _accounts.Verify(accounts => accounts.ConfirmAsync(confirm, It.IsAny<CancellationToken>()), Times.Once);
        _accounts.Verify(accounts => accounts.ResendAsync(resend, It.IsAny<CancellationToken>()), Times.Once);
        _accounts.Verify(accounts => accounts.ForgotAsync(forgot, It.IsAny<CancellationToken>()), Times.Once);
        _accounts.Verify(accounts => accounts.ResetAsync(reset, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Two_factor_commands_delegate_to_the_two_factor_service()
    {
        var userId = Guid.NewGuid();
        var complete = new CompleteTwoFactorLogin { ChallengeToken = "challenge", Code = "123456" };
        var beginEnroll = new BeginTwoFactorEnrollment { ChallengeToken = "challenge", RecoveryAuthorization = "authorization" };
        var confirmEnroll = new ConfirmTwoFactorEnrollment { ChallengeToken = "challenge", Code = "123456" };
        var beginSetup = new BeginTwoFactorSetup { UserId = userId, Password = "Strong!Password1" };
        var confirmSetup = new ConfirmTwoFactorSetup { UserId = userId, Password = "Strong!Password1", Code = "123456" };
        var regenerate = new RegenerateRecoveryCodes { UserId = userId, Password = "Strong!Password1" };
        var disable = new DisableTwoFactor { UserId = userId, Password = "Strong!Password1", Code = "123456" };

        var tokens = new SessionTokens(
            new AccessToken("header.payload.signature", DateTimeOffset.UtcNow.AddMinutes(10)),
            "refresh-token-value",
            DateTimeOffset.UtcNow.AddDays(14));
        var setup = new TwoFactorSetupResult("SHAREDKEY", "otpauth://totp/TaskFlow:sam@example.com?secret=SHAREDKEY");
        var confirmation = new TwoFactorSetupConfirmation(["code-1"]);
        var enrollment = new EnrollmentCompleted(tokens, ["code-1"]);
        var recovery = new RecoveryCodesResult(["code-1"]);

        _twoFactor
            .Setup(service => service.CompleteLoginAsync(complete.ChallengeToken, complete.Code, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<SessionTokens>.Success(tokens));
        _twoFactor
            .Setup(service => service.BeginEnrollmentAsync(beginEnroll.ChallengeToken, beginEnroll.RecoveryAuthorization, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<TwoFactorSetupResult>.Success(setup));
        _twoFactor
            .Setup(service => service.ConfirmEnrollmentAsync(confirmEnroll.ChallengeToken, confirmEnroll.Code, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<EnrollmentCompleted>.Success(enrollment));
        _twoFactor
            .Setup(service => service.BeginSetupAsync(beginSetup.UserId, beginSetup.Password, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<TwoFactorSetupResult>.Success(setup));
        _twoFactor
            .Setup(service => service.ConfirmSetupAsync(confirmSetup.UserId, confirmSetup.Password, confirmSetup.Code, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<TwoFactorSetupConfirmation>.Success(confirmation));
        _twoFactor
            .Setup(service => service.RegenerateRecoveryCodesAsync(regenerate.UserId, regenerate.Password, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<RecoveryCodesResult>.Success(recovery));
        _twoFactor
            .Setup(service => service.DisableAsync(disable.UserId, disable.Password, disable.Code, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success());

        var sut = CreateSut();

        Assert.Equal(tokens, (await sut.Handle(complete, CancellationToken.None)).Value);
        Assert.Equal(setup, (await sut.Handle(beginEnroll, CancellationToken.None)).Value);
        Assert.Equal(enrollment, (await sut.Handle(confirmEnroll, CancellationToken.None)).Value);
        Assert.Equal(setup, (await sut.Handle(beginSetup, CancellationToken.None)).Value);
        Assert.Equal(confirmation, (await sut.Handle(confirmSetup, CancellationToken.None)).Value);
        Assert.Equal(recovery, (await sut.Handle(regenerate, CancellationToken.None)).Value);
        Assert.True((await sut.Handle(disable, CancellationToken.None)).IsSuccess);

        _twoFactor.VerifyAll();
    }
}
