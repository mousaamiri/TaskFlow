using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Common;
using TaskFlow.Application.Contracts;

namespace TaskFlow.Application.Auth;

/// <summary>
/// Dispatches account requests to Identity through <see cref="IAccountService"/>. Request shape is
/// validated before this handler runs by <c>ValidationBehavior</c> and the concrete auth validators.
/// </summary>
public sealed class AuthHandler(IAccountService accounts, ISessionService sessions, ITwoFactorService twoFactor) :
    ICommandHandler<Register>,
    ICommandHandler<Login, LoginOutcome>,
    ICommandHandler<ConfirmEmail>,
    ICommandHandler<ResendConfirmation>,
    ICommandHandler<ForgotPassword>,
    ICommandHandler<ResetPassword>,
    ICommandHandler<RefreshSession, SessionTokens>,
    ICommandHandler<LogoutSession>,
    ICommandHandler<LogoutAllSessions>,
    ICommandHandler<CompleteTwoFactorLogin, SessionTokens>,
    ICommandHandler<BeginTwoFactorEnrollment, TwoFactorSetupResult>,
    ICommandHandler<ConfirmTwoFactorEnrollment, EnrollmentCompleted>,
    ICommandHandler<BeginTwoFactorSetup, TwoFactorSetupResult>,
    ICommandHandler<ConfirmTwoFactorSetup, TwoFactorSetupConfirmation>,
    ICommandHandler<RegenerateRecoveryCodes, RecoveryCodesResult>,
    ICommandHandler<DisableTwoFactor>
{
    public Task<Result> Handle(Register request, CancellationToken cancellationToken) =>
        accounts.RegisterAsync(request, cancellationToken);

    public Task<Result<LoginOutcome>> Handle(Login request, CancellationToken cancellationToken) =>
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

    public Task<Result<SessionTokens>> Handle(CompleteTwoFactorLogin request, CancellationToken cancellationToken) =>
        twoFactor.CompleteLoginAsync(request.ChallengeToken, request.Code, cancellationToken);

    public Task<Result<TwoFactorSetupResult>> Handle(BeginTwoFactorEnrollment request, CancellationToken cancellationToken) =>
        twoFactor.BeginEnrollmentAsync(request.ChallengeToken, request.RecoveryAuthorization, cancellationToken);

    public Task<Result<EnrollmentCompleted>> Handle(ConfirmTwoFactorEnrollment request, CancellationToken cancellationToken) =>
        twoFactor.ConfirmEnrollmentAsync(request.ChallengeToken, request.Code, cancellationToken);

    public Task<Result<TwoFactorSetupResult>> Handle(BeginTwoFactorSetup request, CancellationToken cancellationToken) =>
        twoFactor.BeginSetupAsync(request.UserId, request.Password, cancellationToken);

    public Task<Result<TwoFactorSetupConfirmation>> Handle(ConfirmTwoFactorSetup request, CancellationToken cancellationToken) =>
        twoFactor.ConfirmSetupAsync(request.UserId, request.Password, request.Code, cancellationToken);

    public Task<Result<RecoveryCodesResult>> Handle(RegenerateRecoveryCodes request, CancellationToken cancellationToken) =>
        twoFactor.RegenerateRecoveryCodesAsync(request.UserId, request.Password, cancellationToken);

    public Task<Result> Handle(DisableTwoFactor request, CancellationToken cancellationToken) =>
        twoFactor.DisableAsync(request.UserId, request.Password, request.Code, cancellationToken);
}
