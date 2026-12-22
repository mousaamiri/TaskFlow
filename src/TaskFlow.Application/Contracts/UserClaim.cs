namespace TaskFlow.Application.Contracts;

/// <summary>A claim type/value pair that is safe to carry in a token or expose to a caller.</summary>
public sealed record UserClaim(string Type, string Value);
