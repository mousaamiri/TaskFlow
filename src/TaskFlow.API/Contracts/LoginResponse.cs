using TaskFlow.Application.Contracts;

namespace TaskFlow.API.Contracts;

public sealed record LoginResponse(string AccessToken, string TokenType, DateTimeOffset ExpiresAtUtc)
{
    internal static LoginResponse From(AccessToken token) =>
        new(token.Token, "Bearer", token.ExpiresAtUtc);
}
