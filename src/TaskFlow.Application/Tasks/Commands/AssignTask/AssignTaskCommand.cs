using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Common;
using TaskFlow.Application.Rbac;

namespace TaskFlow.Application.Tasks.Commands.AssignTask;

/// <summary>Assigns a task to an active member of the same project, or unassigns it with a null assignee.</summary>
[RequiresPermission(PermissionCodes.TasksAssign)]
public sealed record AssignTaskCommand(
    Guid ProjectId,
    Guid TaskId,
    Guid? AssigneeId,
    byte[]? ExpectedRowVersion) : ICommand, IConcurrencyErrorSource
{
    public Error ConcurrencyError => ConcurrencyErrors.Task;
}
