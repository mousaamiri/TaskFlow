using Moq;
using TaskFlow.Application.Auth;
using TaskFlow.Application.Common;

namespace TaskFlow.Application.Tests;

public sealed class AuthHandlerTests
{
    private readonly Mock<IAccountService> _accounts = new(MockBehavior.Strict);
    private readonly AuthValidator _validator = new();

    private AuthHandler CreateSut() => new(_accounts.Object, _validator);

    [Fact]
    public async Task Register_with_invalid_email_is_rejected_without_calling_the_account_service()
    {
        var response = await CreateSut().Handle(
            new Register { Email = "invalid", DisplayName = "Sam", Password = "Strong!Password1" },
            CancellationToken.None);

        Assert.False(response.IsSuccess);
        Assert.Equal(ErrorType.Validation, response.Error!.Type);
        Assert.Equal("auth.invalid_request", response.Error.Code);
    }

    [Fact]
    public async Task Register_with_valid_shape_delegates_to_the_account_service()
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
            .ReturnsAsync(Error.Validation("auth.denied", "Invalid credentials."));

        var response = await CreateSut().Handle(request, CancellationToken.None);

        Assert.False(response.IsSuccess);
        Assert.Equal("auth.denied", response.Error!.Code);
    }
}
