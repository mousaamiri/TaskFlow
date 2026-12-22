using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Authorization;
using TaskFlow.Application.Common;
using TaskFlow.Application.Contracts;
using TaskFlow.Domain.Tasks;

namespace TaskFlow.Application.Tasks.Queries.GetProjectTasks;

public sealed class GetProjectTasksQueryHandler(
    ITaskReader reader,
    IProjectAccessReader accessReader,
    IResourceAccess resourceAccess,
    ICurrentUser currentUser)
    : IQueryHandler<GetProjectTasksQuery, PagedResult<TaskDto>>
{
    public async Task<Result<PagedResult<TaskDto>>> Handle(
        GetProjectTasksQuery request,
        CancellationToken cancellationToken)
    {
        if (!ActorGuard.TryGetActor(currentUser, out var actorId, out var authError))
        {
            return authError;
        }

        var membership = await accessReader.FindMembershipAsync(request.ProjectId, actorId, cancellationToken);
        var decision = await resourceAccess.AuthorizeAsync(
            ResourceAccessRequests.ForProject(ResourceOperation.ProjectRead, actorId, request.ProjectId, membership),
            cancellationToken);
        if (!decision.IsAllowed)
        {
            return decision.Error!;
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
        var pageSize = request.PageSize ?? GetProjectTasksQuery.DefaultPageSize;

        return await reader.ListAsync(
            request.ProjectId,
            actorId,
            offset,
            pageSize,
            request.Search,
            status,
            cancellationToken);
    }
}
