using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Common;
using TaskFlow.Domain.Common;
using TaskFlow.Domain.Projects;

namespace TaskFlow.Application.Projects.Commands.CreateProject;

/// <summary>
/// Creates the aggregate and makes the authenticated creator an active local ProjectManager in the same
/// unit of work. Both inserts are saved together by the unit-of-work behavior, so a failed membership
/// insert rolls the project back. The creator membership grants no global capability.
/// </summary>
public sealed class CreateProjectCommandHandler(
    IProjectRepository repository,
    IProjectMemberRepository members,
    ICurrentUser currentUser,
    IUnitOfWork unitOfWork,
    IAccessVersionService accessVersions,
    TimeProvider timeProvider)
    : ICommandHandler<CreateProjectCommand, Guid>
{
    public async Task<Result<Guid>> Handle(CreateProjectCommand request, CancellationToken cancellationToken)
    {
        if (!ActorGuard.TryGetActor(currentUser, out var actorId, out var authError))
        {
            return authError;
        }

        try
        {
            var now = timeProvider.GetUtcNow();
            var project = Project.Create(
                Guid.CreateVersion7(),
                request.Name,
                request.Description,
                now);
            var membership = ProjectMember.Create(
                project.Id,
                actorId,
                ProjectResponsibility.ProjectManager,
                now);

            await unitOfWork.BeginTransactionAsync(cancellationToken);
            repository.Add(project);
            members.Add(membership);

            // Creating the project also creates the creator's active membership, which is an access change;
            // the creator's current token becomes stale and a fresh login is required to manage the project.
            await accessVersions.IncrementAsync(actorId, cancellationToken);
            return project.Id;
        }
        catch (DomainException ex)
        {
            return Error.Validation(ex.Code, ex.Message);
        }
    }
}
