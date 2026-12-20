using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Contracts;

namespace TaskFlow.Application.Projects.Queries.GetProjects;

/// <summary>Reads one page of projects. Offset is the number of rows to skip, not a page number.</summary>
public sealed record GetProjectsQuery(int? Offset, int? PageSize) : IQuery<PagedResult<ProjectDto>>
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;
}
