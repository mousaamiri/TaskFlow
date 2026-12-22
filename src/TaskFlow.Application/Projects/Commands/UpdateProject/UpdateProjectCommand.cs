using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Common;
using TaskFlow.Application.Rbac;

namespace TaskFlow.Application.Projects.Commands.UpdateProject;

/// <summary>
/// Replaces a project's editable fields. The expected row version is the value the API read from the
/// If-Match header, so the write can be rejected when someone else changed the row first.
/// </summary>
[RequiresPermission(PermissionCodes.ProjectsUpdate)]
public sealed record UpdateProjectCommand(
    Guid Id,
    string? Name,
    string? Description,
    byte[]? ExpectedRowVersion) : ICommand, IConcurrencyErrorSource
{
    public Error ConcurrencyError => ConcurrencyErrors.Project;
}
