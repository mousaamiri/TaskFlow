using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Contracts;

namespace TaskFlow.Application.Auth;

public sealed class Login : AuthCommand, ICommand<LoginOutcome>
{
    public required string Password { get; init; }
}
