namespace TaskFlow.Application.Contracts;

public sealed record ProjectDto(
    Guid Id,
    string Name,
    string? Description,
    DateTimeOffset CreatedAtUtc,
    byte[] RowVersion);
