using TaskFlow.Application.Abstractions;

namespace TaskFlow.Application.Projects.Commands.UpdateProject;

/// <summary>
/// Replaces a project's editable fields. The expected row version is the value the API read from the
/// If-Match header, so the write can be rejected when someone else changed the row first.
/// </summary>
public sealed record UpdateProjectCommand(
    Guid Id,
    string? Name,
    string? Description,
    byte[]? ExpectedRowVersion) : ICommand;
