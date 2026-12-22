using TaskFlow.Application.Abstractions;

namespace TaskFlow.Application.Auth;

public sealed class ResetPassword : AuthCommand, ICommand
{
    public required string Token { get; init; }
    public required string NewPassword { get; init; }
}
