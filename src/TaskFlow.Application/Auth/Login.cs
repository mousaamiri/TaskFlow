namespace TaskFlow.Application.Auth;

public sealed class Login : AuthCommand
{
    public required string Password { get; init; }
}
