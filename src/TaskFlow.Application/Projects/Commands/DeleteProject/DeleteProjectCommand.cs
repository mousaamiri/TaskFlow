using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Common;
using TaskFlow.Application.Rbac;

namespace TaskFlow.Application.Projects.Commands.DeleteProject;

/// <summary>Deletes a project, guarded by the row version read from the If-Match header.</summary>
[RequiresPermission(PermissionCodes.ProjectsDelete)]
public sealed record DeleteProjectCommand(Guid Id, byte[]? ExpectedRowVersion) : ICommand, IConcurrencyErrorSource
{
    public Error ConcurrencyError => ConcurrencyErrors.Project;
}
