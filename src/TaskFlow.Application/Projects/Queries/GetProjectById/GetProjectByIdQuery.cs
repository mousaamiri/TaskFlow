using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Contracts;
using TaskFlow.Application.Rbac;

namespace TaskFlow.Application.Projects.Queries.GetProjectById;

/// <summary>Reads one project and returns a DTO; it never returns a tracked entity.</summary>
[RequiresPermission(PermissionCodes.ProjectsRead)]
public sealed record GetProjectByIdQuery(Guid Id) : IQuery<ProjectDto>;
