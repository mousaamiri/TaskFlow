namespace TaskFlow.API.Contracts;

public sealed record ProjectResponse(Guid Id, string Name, string? Description, DateTimeOffset CreatedAtUtc);
