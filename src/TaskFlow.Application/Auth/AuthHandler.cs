using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Common;
using TaskFlow.Application.Contracts;

namespace TaskFlow.Application.Auth;

/// <summary>
/// Dispatches account requests to Identity through <see cref="IAccountService"/>. Request shape is
/// validated before this handler runs by <c>ValidationBehavior</c> and the concrete auth validators.
/// </summary>
public sealed class AuthHandler(IAccountService accounts) :
    ICommandHandler<Register>,
    ICommandHandler<Login, AccessToken>,
    ICommandHandler<ConfirmEmail>,
    ICommandHandler<ResendConfirmation>,
    ICommandHandler<ForgotPassword>,
    ICommandHandler<ResetPassword>
{
    public Task<Result> Handle(Register request, CancellationToken cancellationToken) =>
        accounts.RegisterAsync(request, cancellationToken);

    public Task<Result<AccessToken>> Handle(Login request, CancellationToken cancellationToken) =>
        accounts.LoginAsync(request, cancellationToken);

    public Task<Result> Handle(ConfirmEmail request, CancellationToken cancellationToken) =>
        accounts.ConfirmAsync(request, cancellationToken);

    public Task<Result> Handle(ResendConfirmation request, CancellationToken cancellationToken) =>
        accounts.ResendAsync(request, cancellationToken);

    public Task<Result> Handle(ForgotPassword request, CancellationToken cancellationToken) =>
        accounts.ForgotAsync(request, cancellationToken);

    public Task<Result> Handle(ResetPassword request, CancellationToken cancellationToken) =>
        accounts.ResetAsync(request, cancellationToken);
}
