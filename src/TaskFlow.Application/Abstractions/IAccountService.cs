using TaskFlow.Application.Common;

namespace TaskFlow.Application.Auth;

public interface IAccountService
{
    Task<Result> RegisterAsync(Register request, CancellationToken cancellationToken);
    Task<Result> LoginAsync(Login request, CancellationToken cancellationToken);
    Task<Result> ConfirmAsync(ConfirmEmail request, CancellationToken cancellationToken);
    Task<Result> ResendAsync(ResendConfirmation request, CancellationToken cancellationToken);
    Task<Result> ForgotAsync(ForgotPassword request, CancellationToken cancellationToken);
    Task<Result> ResetAsync(ResetPassword request, CancellationToken cancellationToken);
}
