using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Authorization;
using TaskFlow.Application.Common;
using TaskFlow.Domain.Common;

namespace TaskFlow.Application.Projects.Commands.UpdateProject;

/// <summary>
/// Loads the tracked aggregate inside the project lock, verifies active local management through the
/// shared resource-access rules, applies the domain rules, and stamps the expected version.
/// </summary>
public sealed class UpdateProjectCommandHandler(
    IProjectRepository repository,
    IProjectMemberRepository members,
    IResourceAccess resourceAccess,
    ICurrentUser currentUser,
    IUnitOfWork unitOfWork,
    IDatabaseLock databaseLock)
    : ICommandHandler<UpdateProjectCommand>
{
    public async Task<Result> Handle(UpdateProjectCommand request, CancellationToken cancellationToken)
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
            ResourceAccessRequests.ForProject(ResourceOperation.ProjectUpdate, actorId, request.Id, membership),
            cancellationToken);
        if (!decision.IsAllowed)
        {
            return decision.Error!;
        }

        if (!project.RowVersion.AsSpan().SequenceEqual(expectedVersion))
        {
            return ConcurrencyErrors.Project;
        }

        try
        {
            project.Update(request.Name, request.Description);
        }
        catch (DomainException ex)
        {
            return Error.Validation(ex.Code, ex.Message);
        }

        repository.SetExpectedRowVersion(project, expectedVersion);

        return Result.Success();
    }
}
