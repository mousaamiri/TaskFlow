namespace TaskFlow.API.Contracts;

public sealed record LoginResponse(
    string AccessToken,
    string TokenType,
    DateTimeOffset ExpiresAtUtc,
    string Status = "authenticated");
