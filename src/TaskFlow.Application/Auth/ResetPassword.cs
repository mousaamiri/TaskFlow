namespace TaskFlow.Application.Auth;

public sealed class ResetPassword : AuthCommand
{
    public required string Token { get; init; }
    public required string NewPassword { get; init; }
}
