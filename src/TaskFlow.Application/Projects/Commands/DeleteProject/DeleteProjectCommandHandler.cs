using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Common;

namespace TaskFlow.Application.Projects.Commands.DeleteProject;

/// <summary>
/// Loads the tracked aggregate, stamps the expected version and marks it for removal. The unit-of-work
/// behavior saves the removal and reports a concurrency conflict when the row already changed.
/// </summary>
public sealed class DeleteProjectCommandHandler(IProjectRepository repository)
    : ICommandHandler<DeleteProjectCommand>
{
    public async Task<Result> Handle(DeleteProjectCommand request, CancellationToken cancellationToken)
    {
        // The validation behavior already rejected a missing version, and the same shared rule runs here
        // so a direct handler call can never stamp a null version onto the tracked entity.
        if (!ProjectWritePreconditions.TryGetRowVersion(
                request.ExpectedRowVersion,
                out var expectedVersion,
                out var missingVersion))
        {
            return missingVersion;
        }

        var project = await repository.GetByIdAsync(request.Id, cancellationToken);
        if (project is null)
        {
            return Error.NotFound("project.not_found", "Project was not found.");
        }

        repository.SetExpectedRowVersion(project, expectedVersion);
        repository.Remove(project);

        return Result.Success();
    }
}
