using TaskFlow.Application.Abstractions;

namespace TaskFlow.Application.Auth;

/// <summary>Revokes every session of the authenticated user and bumps the access version.</summary>
public sealed class LogoutAllSessions : ICommand
{
    public required Guid UserId { get; init; }
}
