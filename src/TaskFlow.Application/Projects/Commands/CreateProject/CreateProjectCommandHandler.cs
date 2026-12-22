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
    TimeProvider timeProvider)
    : ICommandHandler<CreateProjectCommand, Guid>
{
    public Task<Result<Guid>> Handle(CreateProjectCommand request, CancellationToken cancellationToken)
    {
        if (!ActorGuard.TryGetActor(currentUser, out var actorId, out var authError))
        {
            return Task.FromResult<Result<Guid>>(authError);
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

            repository.Add(project);
            members.Add(membership);

            return Task.FromResult<Result<Guid>>(project.Id);
        }
        catch (DomainException ex)
        {
            return Task.FromResult<Result<Guid>>(Error.Validation(ex.Code, ex.Message));
        }
    }
}
