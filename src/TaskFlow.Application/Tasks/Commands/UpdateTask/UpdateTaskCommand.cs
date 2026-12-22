using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Common;
using TaskFlow.Application.Rbac;

namespace TaskFlow.Application.Tasks.Commands.UpdateTask;

/// <summary>Replaces editable task details (title, description, due date) with an If-Match version.</summary>
[RequiresPermission(PermissionCodes.TasksUpdate)]
public sealed record UpdateTaskCommand(
    Guid ProjectId,
    Guid TaskId,
    string? Title,
    string? Description,
    DateTimeOffset? DueAtUtc,
    byte[]? ExpectedRowVersion) : ICommand, IConcurrencyErrorSource
{
    public Error ConcurrencyError => ConcurrencyErrors.Task;
}
