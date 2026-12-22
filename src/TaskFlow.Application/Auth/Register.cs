using TaskFlow.Application.Abstractions;

namespace TaskFlow.Application.Auth;

public sealed class Register : AuthCommand, ICommand
{
    public required string DisplayName { get; init; }
    public string? Department { get; init; }
    public required string Password { get; init; }
}
