using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Rbac;

namespace TaskFlow.Application.Tasks.Commands.CreateTask;

/// <summary>
/// Creates a task in a project. CreatedBy always comes from the authenticated actor; an optional assignee
/// additionally requires Tasks.Assign and an active membership in the same project.
/// </summary>
[RequiresPermission(PermissionCodes.TasksCreate)]
public sealed record CreateTaskCommand(
    Guid ProjectId,
    string? Title,
    string? Description,
    Guid? AssigneeId,
    DateTimeOffset? DueAtUtc) : ICommand<Guid>;
