using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Common;
using TaskFlow.Application.Rbac;

namespace TaskFlow.Application.Tasks.Commands.ChangeTaskStatus;

/// <summary>Moves a task through the normal Todo → InProgress → Done transitions with an If-Match version.</summary>
[RequiresPermission(PermissionCodes.TasksUpdate)]
public sealed record ChangeTaskStatusCommand(
    Guid ProjectId,
    Guid TaskId,
    string? Status,
    byte[]? ExpectedRowVersion) : ICommand, IConcurrencyErrorSource
{
    public Error ConcurrencyError => ConcurrencyErrors.Task;
}
