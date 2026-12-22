using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Common;
using TaskFlow.Application.Contracts;
using TaskFlow.Domain.Tasks;

namespace TaskFlow.Application.Tasks.Queries.GetMyTasks;

public sealed class GetMyTasksQueryHandler(ITaskReader reader, ICurrentUser currentUser)
    : IQueryHandler<GetMyTasksQuery, PagedResult<TaskDto>>
{
    public async Task<Result<PagedResult<TaskDto>>> Handle(
        GetMyTasksQuery request,
        CancellationToken cancellationToken)
    {
        if (!ActorGuard.TryGetActor(currentUser, out var actorId, out var authError))
        {
            return authError;
        }

        TaskItemStatus? status = null;
        if (request.Status is not null)
        {
            if (!EnumParsing.TryParseDefined<TaskItemStatus>(request.Status, out var parsed))
            {
                return Error.Validation("task.status.invalid", "Task status is invalid.");
            }

            status = parsed;
        }

        var offset = request.Offset ?? 0;
        var pageSize = request.PageSize ?? GetMyTasksQuery.DefaultPageSize;

        return await reader.ListMyTasksAsync(
            actorId,
            offset,
            pageSize,
            request.Search,
            status,
            cancellationToken);
    }
}
