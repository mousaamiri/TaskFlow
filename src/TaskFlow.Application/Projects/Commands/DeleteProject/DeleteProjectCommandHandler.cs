using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Authorization;
using TaskFlow.Application.Common;

namespace TaskFlow.Application.Projects.Commands.DeleteProject;

/// <summary>
/// Loads the tracked aggregate inside the project lock, verifies active local management, rejects a real
/// business dependency (tasks) with 409, then stamps the expected version and marks the project for
/// removal. Membership rows belong to the project and are removed with it; task history never is.
/// </summary>
public sealed class DeleteProjectCommandHandler(
    IProjectRepository repository,
    IProjectMemberRepository members,
    ITaskRepository tasks,
    IResourceAccess resourceAccess,
    ICurrentUser currentUser,
    IUnitOfWork unitOfWork,
    IDatabaseLock databaseLock,
    IAccessVersionService accessVersions)
    : ICommandHandler<DeleteProjectCommand>
{
    public async Task<Result> Handle(DeleteProjectCommand request, CancellationToken cancellationToken)
    {
        if (!ActorGuard.TryGetActor(currentUser, out var actorId, out var authError))
        {
            return authError;
        }

        // The validation behavior already rejected a missing version, and the same shared rule runs here
        // so a direct handler call can never stamp a null version onto the tracked entity.
        if (!ProjectWritePreconditions.TryGetRowVersion(
                request.ExpectedRowVersion,
                out var expectedVersion,
                out var missingVersion))
        {
            return missingVersion;
        }

        await unitOfWork.BeginTransactionAsync(cancellationToken);
        await databaseLock.AcquireAsync(ProjectLocks.ForProject(request.Id), cancellationToken);

        var project = await repository.GetByIdAsync(request.Id, cancellationToken);
        if (project is null)
        {
            return Error.NotFound("project.not_found", "Project was not found.");
        }

        var membership = await members.FindAsync(request.Id, actorId, cancellationToken);
        var decision = await resourceAccess.AuthorizeAsync(
            ResourceAccessRequests.ForProject(ResourceOperation.ProjectDelete, actorId, request.Id, membership),
            cancellationToken);
        if (!decision.IsAllowed)
        {
            return decision.Error!;
        }

        if (await tasks.AnyForProjectAsync(request.Id, cancellationToken))
        {
            return Error.Conflict("project.has_tasks", "Project has tasks and cannot be deleted.");
        }

        repository.SetExpectedRowVersion(project, expectedVersion);
        repository.Remove(project);

        // Deleting the project removes the active memberships, so every active member's access changes.
        await accessVersions.IncrementActiveProjectMembersAsync(request.Id, cancellationToken);
        return Result.Success();
    }
}
