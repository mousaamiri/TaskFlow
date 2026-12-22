using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Contracts;
using TaskFlow.Application.Rbac;

namespace TaskFlow.Application.Tasks.Queries.GetMyTasks;

/// <summary>Reads tasks assigned to the current actor in projects where the actor is an active member.</summary>
[RequiresPermission(PermissionCodes.TasksRead)]
public sealed record GetMyTasksQuery(
    int? Offset,
    int? PageSize,
    string? Search = null,
    string? Status = null) : IQuery<PagedResult<TaskDto>>
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;
    public const int MaxSearchLength = 200;
}
