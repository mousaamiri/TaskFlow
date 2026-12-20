using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Common;
using TaskFlow.Domain.Common;
using TaskFlow.Domain.Projects;

namespace TaskFlow.Application.Projects.Commands.CreateProject;

/// <summary>
/// Creates the aggregate and adds it to the write-side repository. The unit-of-work behavior owns
/// SaveChanges, so this handler neither persists nor maps concurrency.
/// </summary>
public sealed class CreateProjectCommandHandler(IProjectRepository repository, TimeProvider timeProvider)
    : ICommandHandler<CreateProjectCommand, Guid>
{
    public Task<Result<Guid>> Handle(CreateProjectCommand request, CancellationToken cancellationToken)
    {
        Project project;
        try
        {
            project = Project.Create(
                Guid.CreateVersion7(),
                request.Name,
                request.Description,
                timeProvider.GetUtcNow());
        }
        catch (DomainException ex)
        {
            return Task.FromResult<Result<Guid>>(Error.Validation(ex.Code, ex.Message));
        }

        repository.Add(project);

        return Task.FromResult<Result<Guid>>(project.Id);
    }
}
