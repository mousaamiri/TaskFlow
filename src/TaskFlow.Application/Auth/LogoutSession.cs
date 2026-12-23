using TaskFlow.Application.Abstractions;

namespace TaskFlow.Application.Auth;

/// <summary>Revokes the session identified by the refresh cookie. Idempotent.</summary>
public sealed class LogoutSession : ICommand
{
    public string? RefreshToken { get; init; }
}
