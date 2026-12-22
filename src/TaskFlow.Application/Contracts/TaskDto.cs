using TaskFlow.Domain.Tasks;

namespace TaskFlow.Application.Contracts;

public sealed record TaskDto(
    Guid Id,
    Guid ProjectId,
    string Title,
    string? Description,
    TaskItemStatus Status,
    Guid? AssigneeId,
    Guid CreatedBy,
    DateTimeOffset? DueAtUtc,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    DateTimeOffset? ReopenedAtUtc,
    string? LastReopenReason,
    byte[] RowVersion);
