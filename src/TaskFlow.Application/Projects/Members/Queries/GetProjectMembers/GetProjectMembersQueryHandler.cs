using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Authorization;
using TaskFlow.Application.Common;
using TaskFlow.Application.Contracts;

namespace TaskFlow.Application.Projects.Members.Queries.GetProjectMembers;

public sealed class GetProjectMembersQueryHandler(
    IProjectMemberReader reader,
    IProjectAccessReader accessReader,
    IResourceAccess resourceAccess,
    ICurrentUser currentUser)
    : IQueryHandler<GetProjectMembersQuery, PagedResult<ProjectMemberDto>>
{
    public async Task<Result<PagedResult<ProjectMemberDto>>> Handle(
        GetProjectMembersQuery request,
        CancellationToken cancellationToken)
    {
        if (!ActorGuard.TryGetActor(currentUser, out var actorId, out var authError))
        {
            return authError;
        }

        var membership = await accessReader.FindMembershipAsync(request.ProjectId, actorId, cancellationToken);
        var decision = await resourceAccess.AuthorizeAsync(
            ResourceAccessRequests.ForProject(ResourceOperation.MemberList, actorId, request.ProjectId, membership),
            cancellationToken);
        if (!decision.IsAllowed)
        {
            return decision.Error!;
        }

        var offset = request.Offset ?? 0;
        var pageSize = request.PageSize ?? GetProjectMembersQuery.DefaultPageSize;

        return await reader.ListAsync(
            request.ProjectId,
            actorId,
            offset,
            pageSize,
            request.IsActive,
            cancellationToken);
    }
}
