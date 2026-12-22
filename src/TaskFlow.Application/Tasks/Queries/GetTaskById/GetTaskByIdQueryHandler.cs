using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Authorization;
using TaskFlow.Application.Common;
using TaskFlow.Application.Contracts;

namespace TaskFlow.Application.Tasks.Queries.GetTaskById;

public sealed class GetTaskByIdQueryHandler(
    ITaskReader reader,
    IProjectAccessReader accessReader,
    IResourceAccess resourceAccess,
    ICurrentUser currentUser)
    : IQueryHandler<GetTaskByIdQuery, TaskDto>
{
    public async Task<Result<TaskDto>> Handle(GetTaskByIdQuery request, CancellationToken cancellationToken)
    {
        if (!ActorGuard.TryGetActor(currentUser, out var actorId, out var authError))
        {
            return authError;
        }

        var task = await reader.GetByIdAsync(request.ProjectId, request.TaskId, cancellationToken);
        if (task is null)
        {
            return Error.NotFound("task.not_found", "Task was not found.");
        }

        var membership = await accessReader.FindMembershipAsync(request.ProjectId, actorId, cancellationToken);
        var decision = await resourceAccess.AuthorizeAsync(
            ResourceAccessRequests.ForTask(
                ResourceOperation.TaskRead,
                actorId,
                request.ProjectId,
                request.TaskId,
                task.AssigneeId,
                task.CreatedBy,
                membership),
            cancellationToken);

        return decision.IsAllowed ? task : decision.Error!;
    }
}
