using System.Text.Json.Serialization;

namespace TaskFlow.API.Contracts;

/// <summary>HTTP input for creating a task. CreatedBy and ProjectId are never accepted from the body.</summary>
public sealed record CreateTaskRequest(
    string? Title,
    string? Description,
    Guid? AssigneeId,
    DateTimeOffset? DueAtUtc);

/// <summary>HTTP input for replacing editable task details.</summary>
public sealed record UpdateTaskRequest(string? Title, string? Description, DateTimeOffset? DueAtUtc);

/// <summary>HTTP input for the normal status transition endpoint.</summary>
public sealed record ChangeTaskStatusRequest(string? Status);

/// <summary>HTTP input for assigning (or unassigning with null) a task.</summary>
public sealed record AssignTaskRequest(Guid? AssigneeId);

/// <summary>HTTP input for reopening a completed task; a reason is required.</summary>
public sealed record ReopenTaskRequest(string? Reason);

/// <summary>HTTP response returned when a task is created.</summary>
public sealed record CreatedTaskResponse(Guid Id);

/// <summary>HTTP representation of a task. The etag is opaque; raw rowVersion is never exposed.</summary>
public sealed record TaskResponse(
    Guid Id,
    Guid ProjectId,
    string Title,
    string? Description,
    string Status,
    Guid? AssigneeId,
    Guid CreatedBy,
    DateTimeOffset? DueAtUtc,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    DateTimeOffset? ReopenedAtUtc,
    string? LastReopenReason,
    [property: JsonPropertyName("etag")]
    string ETag);
