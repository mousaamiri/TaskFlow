using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Contracts;

namespace TaskFlow.Application.Auth;

/// <summary>Rotates the refresh token presented in the refresh cookie and issues a new access token.</summary>
public sealed class RefreshSession : ICommand<SessionTokens>
{
    public required string RefreshToken { get; init; }
}
