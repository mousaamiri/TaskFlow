using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Contracts;
using TaskFlow.Application.Rbac;

namespace TaskFlow.Application.Tasks.Queries.GetProjectTasks;

/// <summary>Reads one page of tasks in a project within the actor's local scope.</summary>
[RequiresPermission(PermissionCodes.TasksRead)]
public sealed record GetProjectTasksQuery(
    Guid ProjectId,
    int? Offset,
    int? PageSize,
    string? Search = null,
    string? Status = null) : IQuery<PagedResult<TaskDto>>
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;
    public const int MaxSearchLength = 200;
}
