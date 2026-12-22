using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Authorization;
using TaskFlow.Application.Common;
using TaskFlow.Application.Contracts;

namespace TaskFlow.Application.Projects.Queries.GetProjectById;

/// <summary>
/// Reads a single project through the read-side abstraction without tracking, after the shared
/// record-level rules confirm the actor is an active member. Non-members receive 404.
/// </summary>
public sealed class GetProjectByIdQueryHandler(
    IProjectReader reader,
    IProjectAccessReader accessReader,
    IResourceAccess resourceAccess,
    ICurrentUser currentUser)
    : IQueryHandler<GetProjectByIdQuery, ProjectDto>
{
    public async Task<Result<ProjectDto>> Handle(GetProjectByIdQuery request, CancellationToken cancellationToken)
    {
        if (!ActorGuard.TryGetActor(currentUser, out var actorId, out var authError))
        {
            return authError;
        }

        var membership = await accessReader.FindMembershipAsync(request.Id, actorId, cancellationToken);
        var decision = await resourceAccess.AuthorizeAsync(
            ResourceAccessRequests.ForProject(ResourceOperation.ProjectRead, actorId, request.Id, membership),
            cancellationToken);
        if (!decision.IsAllowed)
        {
            return decision.Error!;
        }

        var project = await reader.GetByIdAsync(request.Id, cancellationToken);

        return project is null
            ? Error.NotFound("project.not_found", "Project was not found.")
            : project;
    }
}
