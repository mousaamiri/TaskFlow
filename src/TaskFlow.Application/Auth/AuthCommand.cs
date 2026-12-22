namespace TaskFlow.Application.Auth;

// Identity manages persistence itself, including failed login attempts.
public abstract class AuthCommand
{
    public required string Email { get; init; }
}
