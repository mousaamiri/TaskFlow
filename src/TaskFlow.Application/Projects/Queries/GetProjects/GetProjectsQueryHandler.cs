using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Common;
using TaskFlow.Application.Contracts;

namespace TaskFlow.Application.Projects.Queries.GetProjects;

/// <summary>
/// Applies the published paging defaults (the validation behavior already rejected invalid values) and
/// delegates the membership-filtered projection, ordering and database-side paging to the read-side
/// abstraction. It never writes.
/// </summary>
public sealed class GetProjectsQueryHandler(IProjectReader reader, ICurrentUser currentUser)
    : IQueryHandler<GetProjectsQuery, PagedResult<ProjectDto>>
{
    public async Task<Result<PagedResult<ProjectDto>>> Handle(
        GetProjectsQuery request,
        CancellationToken cancellationToken)
    {
        if (!ActorGuard.TryGetActor(currentUser, out var actorId, out var authError))
        {
            return authError;
        }

        var offset = request.Offset ?? 0;
        var pageSize = request.PageSize ?? GetProjectsQuery.DefaultPageSize;

        return await reader.ListAsync(actorId, offset, pageSize, request.Search, cancellationToken);
    }
}
