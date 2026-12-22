using TaskFlow.Application.Abstractions;

namespace TaskFlow.Application.Auth;

public sealed class ConfirmEmail : AuthCommand, ICommand
{
    public required string Token { get; init; }
}
