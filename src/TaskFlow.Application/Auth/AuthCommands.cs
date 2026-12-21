using FluentValidation;
using MediatR;
using TaskFlow.Application.Common;

namespace TaskFlow.Application.Auth;

// Identity manages persistence itself, including failed login attempts.
public abstract class AuthCommand : IRequest<Result>
{
    public required string Email { get; init; }
}

public sealed class Register : AuthCommand
{
    public required string DisplayName { get; init; }
    public string? Department { get; init; }
    public required string Password { get; init; }
}

public sealed class Login : AuthCommand
{
    public required string Password { get; init; }
}

public sealed class ConfirmEmail : AuthCommand
{
    public required string Token { get; init; }
}

public sealed class ResendConfirmation : AuthCommand { }
public sealed class ForgotPassword : AuthCommand { }

public sealed class ResetPassword : AuthCommand
{
    public required string Token { get; init; }
    public required string NewPassword { get; init; }
}

public sealed class AuthValidator : AbstractValidator<AuthCommand>
{
    public AuthValidator()
    {
        RuleFor(x => x.Email).NotEmpty().MaximumLength(256).EmailAddress()
            .Must(value => value != null && !value.Any(char.IsWhiteSpace));
        When(x => x is Register, () =>
        {
            RuleFor(x => ((Register)x).DisplayName).NotEmpty().MaximumLength(100);
            RuleFor(x => ((Register)x).Department).MaximumLength(100);
            RuleFor(x => ((Register)x).Password).NotEmpty().Length(12, 256);
        });
        When(x => x is Login, () => RuleFor(x => ((Login)x).Password).NotEmpty().MaximumLength(256));
        When(x => x is ConfirmEmail, () => RuleFor(x => ((ConfirmEmail)x).Token).NotEmpty().MaximumLength(4096));
        When(x => x is ResetPassword, () =>
        {
            RuleFor(x => ((ResetPassword)x).Token).NotEmpty().MaximumLength(4096);
            RuleFor(x => ((ResetPassword)x).NewPassword).NotEmpty().Length(12, 256);
        });
    }
}

public interface IAccountService
{
    Task<Result> RegisterAsync(Register request, CancellationToken cancellationToken);
    Task<Result> LoginAsync(Login request, CancellationToken cancellationToken);
    Task<Result> ConfirmAsync(ConfirmEmail request, CancellationToken cancellationToken);
    Task<Result> ResendAsync(ResendConfirmation request, CancellationToken cancellationToken);
    Task<Result> ForgotAsync(ForgotPassword request, CancellationToken cancellationToken);
    Task<Result> ResetAsync(ResetPassword request, CancellationToken cancellationToken);
}

public sealed class AuthHandler(IAccountService accounts, AuthValidator validator) :
    IRequestHandler<Register, Result>, IRequestHandler<Login, Result>, IRequestHandler<ConfirmEmail, Result>,
    IRequestHandler<ResendConfirmation, Result>, IRequestHandler<ForgotPassword, Result>, IRequestHandler<ResetPassword, Result>
{
    public Task<Result> Handle(Register request, CancellationToken cancellationToken) =>
        Execute(request, accounts.RegisterAsync, cancellationToken);
    public Task<Result> Handle(Login request, CancellationToken cancellationToken) =>
        Execute(request, accounts.LoginAsync, cancellationToken);
    public Task<Result> Handle(ConfirmEmail request, CancellationToken cancellationToken) =>
        Execute(request, accounts.ConfirmAsync, cancellationToken);
    public Task<Result> Handle(ResendConfirmation request, CancellationToken cancellationToken) =>
        Execute(request, accounts.ResendAsync, cancellationToken);
    public Task<Result> Handle(ForgotPassword request, CancellationToken cancellationToken) =>
        Execute(request, accounts.ForgotAsync, cancellationToken);
    public Task<Result> Handle(ResetPassword request, CancellationToken cancellationToken) =>
        Execute(request, accounts.ResetAsync, cancellationToken);

    private Task<Result> Execute<T>(T request, Func<T, CancellationToken, Task<Result>> action, CancellationToken cancellationToken)
        where T : AuthCommand => validator.Validate(request).IsValid
            ? action(request, cancellationToken)
            : Task.FromResult(Result.Failure(Error.Validation("auth.invalid_request", "Invalid account request.")));
}
