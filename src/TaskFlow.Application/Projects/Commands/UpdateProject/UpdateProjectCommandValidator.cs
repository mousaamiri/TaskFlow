using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Common;

namespace TaskFlow.Application.Projects.Commands.UpdateProject;

/// <summary>Requires the row version the caller based the change on before the handler runs.</summary>
public sealed class UpdateProjectCommandValidator : IValidator<UpdateProjectCommand>
{
    public IReadOnlyList<Error> Validate(UpdateProjectCommand request) =>
        ProjectWritePreconditions.RequireRowVersion(request.ExpectedRowVersion) is { } error ? [error] : [];
}
