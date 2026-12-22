using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Contracts;
using TaskFlow.Application.Rbac;

namespace TaskFlow.Application.Projects.Queries.GetProjects;

/// <summary>Reads one page of projects. Offset is the number of rows to skip, not a page number.</summary>
[RequiresPermission(PermissionCodes.ProjectsRead)]
public sealed record GetProjectsQuery(int? Offset, int? PageSize, string? Search = null) : IQuery<PagedResult<ProjectDto>>
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;
    public const int MaxSearchLength = 200;
}
