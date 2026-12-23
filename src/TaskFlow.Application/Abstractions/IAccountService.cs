using TaskFlow.Application.Common;
using TaskFlow.Application.Contracts;

namespace TaskFlow.Application.Auth;

public interface IAccountService
{
    Task<Result> RegisterAsync(Register request, CancellationToken cancellationToken);
    Task<Result<SessionTokens>> LoginAsync(Login request, CancellationToken cancellationToken);
    Task<Result> ConfirmAsync(ConfirmEmail request, CancellationToken cancellationToken);
    Task<Result> ResendAsync(ResendConfirmation request, CancellationToken cancellationToken);
    Task<Result> ForgotAsync(ForgotPassword request, CancellationToken cancellationToken);
    Task<Result> ResetAsync(ResetPassword request, CancellationToken cancellationToken);
}
