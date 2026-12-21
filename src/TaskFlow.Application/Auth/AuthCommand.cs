using TaskFlow.Application.Abstractions;

namespace TaskFlow.Application.Auth;

// Identity manages persistence itself, including failed login attempts.
public abstract class AuthCommand : ICommand
{
    public required string Email { get; init; }
}
