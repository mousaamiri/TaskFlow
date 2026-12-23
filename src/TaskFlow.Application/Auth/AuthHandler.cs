using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Common;
using TaskFlow.Application.Contracts;

namespace TaskFlow.Application.Auth;

/// <summary>
/// Dispatches account requests to Identity through <see cref="IAccountService"/>. Request shape is
/// validated before this handler runs by <c>ValidationBehavior</c> and the concrete auth validators.
/// </summary>
public sealed class AuthHandler(IAccountService accounts, ISessionService sessions) :
    ICommandHandler<Register>,
    ICommandHandler<Login, SessionTokens>,
    ICommandHandler<ConfirmEmail>,
    ICommandHandler<ResendConfirmation>,
    ICommandHandler<ForgotPassword>,
    ICommandHandler<ResetPassword>,
    ICommandHandler<RefreshSession, SessionTokens>,
    ICommandHandler<LogoutSession>,
    ICommandHandler<LogoutAllSessions>
{
    public Task<Result> Handle(Register request, CancellationToken cancellationToken) =>
        accounts.RegisterAsync(request, cancellationToken);

    public Task<Result<SessionTokens>> Handle(Login request, CancellationToken cancellationToken) =>
        accounts.LoginAsync(request, cancellationToken);

    public Task<Result> Handle(ConfirmEmail request, CancellationToken cancellationToken) =>
        accounts.ConfirmAsync(request, cancellationToken);

    public Task<Result> Handle(ResendConfirmation request, CancellationToken cancellationToken) =>
        accounts.ResendAsync(request, cancellationToken);

    public Task<Result> Handle(ForgotPassword request, CancellationToken cancellationToken) =>
        accounts.ForgotAsync(request, cancellationToken);

    public Task<Result> Handle(ResetPassword request, CancellationToken cancellationToken) =>
        accounts.ResetAsync(request, cancellationToken);

    public Task<Result<SessionTokens>> Handle(RefreshSession request, CancellationToken cancellationToken) =>
        sessions.RefreshAsync(request.RefreshToken, cancellationToken);

    public async Task<Result> Handle(LogoutSession request, CancellationToken cancellationToken)
    {
        await sessions.LogoutAsync(request.RefreshToken, cancellationToken);
        return Result.Success();
    }

    public Task<Result> Handle(LogoutAllSessions request, CancellationToken cancellationToken) =>
        sessions.LogoutAllAsync(request.UserId, cancellationToken);
}
