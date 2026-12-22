using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Common;
using TaskFlow.Application.Rbac;

namespace TaskFlow.Application.Tasks.Commands.ReopenTask;

/// <summary>Reopens a completed task to Todo with a required reason; only local managers/leaders may do this.</summary>
[RequiresPermission(PermissionCodes.TasksUpdate)]
public sealed record ReopenTaskCommand(
    Guid ProjectId,
    Guid TaskId,
    string? Reason,
    byte[]? ExpectedRowVersion) : ICommand, IConcurrencyErrorSource
{
    public Error ConcurrencyError => ConcurrencyErrors.Task;
}
