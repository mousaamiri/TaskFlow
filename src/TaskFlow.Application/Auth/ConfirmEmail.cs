namespace TaskFlow.Application.Auth;

public sealed class ConfirmEmail : AuthCommand
{
    public required string Token { get; init; }
}
