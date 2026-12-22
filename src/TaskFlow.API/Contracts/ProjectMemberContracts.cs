using System.Text.Json.Serialization;

namespace TaskFlow.API.Contracts;

/// <summary>HTTP input for adding or reactivating a project member.</summary>
public sealed record AddProjectMemberRequest(Guid UserId, string? Responsibility);

/// <summary>HTTP input for changing a member's local responsibility.</summary>
public sealed record ChangeProjectMemberRoleRequest(string? Responsibility);

/// <summary>HTTP response returned when a member is added or reactivated.</summary>
public sealed record CreatedProjectMemberResponse(Guid UserId);

/// <summary>HTTP representation of a member. The etag is opaque; raw rowVersion is never exposed.</summary>
public sealed record ProjectMemberResponse(
    Guid ProjectId,
    Guid UserId,
    string Responsibility,
    bool IsActive,
    DateTimeOffset JoinedAtUtc,
    [property: JsonPropertyName("etag")]
    string ETag);
