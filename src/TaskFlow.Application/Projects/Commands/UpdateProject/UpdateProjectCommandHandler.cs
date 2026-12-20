using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Common;
using TaskFlow.Domain.Common;

namespace TaskFlow.Application.Projects.Commands.UpdateProject;

/// <summary>
/// Loads the tracked aggregate, applies the domain rules, and stamps the version the caller based its
/// change on. The validation behavior guarantees a row version is present, and the unit-of-work behavior
/// saves the change and reports a concurrency conflict.
/// </summary>
public sealed class UpdateProjectCommandHandler(IProjectRepository repository)
    : ICommandHandler<UpdateProjectCommand>
{
    public async Task<Result> Handle(UpdateProjectCommand request, CancellationToken cancellationToken)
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
