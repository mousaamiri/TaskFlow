namespace TaskFlow.Application.Contracts;

public sealed record AccessToken(string Token, DateTimeOffset ExpiresAtUtc);
