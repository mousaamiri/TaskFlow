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

    private AuthHandler CreateSut() => new(_accounts.Object, _sessions.Object);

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
            .ReturnsAsync(Result<SessionTokens>.Failure([Error.Unauthorized("auth.denied", "Invalid credentials.")]));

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
            .ReturnsAsync(Result<SessionTokens>.Success(token));

        var response = await CreateSut().Handle(request, CancellationToken.None);

        Assert.True(response.IsSuccess);
        Assert.Equal(token, response.Value);
        _accounts.Verify(accounts => accounts.LoginAsync(request, It.IsAny<CancellationToken>()), Times.Once);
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
}
