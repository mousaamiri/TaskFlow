using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Contracts;
using TaskFlow.Application.Rbac;

namespace TaskFlow.Application.Tasks.Queries.GetTaskById;

/// <summary>Reads one task scoped by both project id and task id, then applies the shared read scope.</summary>
[RequiresPermission(PermissionCodes.TasksRead)]
public sealed record GetTaskByIdQuery(Guid ProjectId, Guid TaskId) : IQuery<TaskDto>;
