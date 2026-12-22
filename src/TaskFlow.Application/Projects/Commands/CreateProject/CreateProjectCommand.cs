using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Rbac;

namespace TaskFlow.Application.Projects.Commands.CreateProject;

/// <summary>Creates a project from the caller-supplied editable fields.</summary>
[RequiresPermission(PermissionCodes.ProjectsCreate)]
public sealed record CreateProjectCommand(string? Name, string? Description) : ICommand<Guid>;
