using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Common;

namespace TaskFlow.Application.Projects.Commands.DeleteProject;

/// <summary>Requires the row version the caller based the deletion on before the handler runs.</summary>
public sealed class DeleteProjectCommandValidator : IValidator<DeleteProjectCommand>
{
    public IReadOnlyList<Error> Validate(DeleteProjectCommand request) =>
        ProjectWritePreconditions.RequireRowVersion(request.ExpectedRowVersion) is { } error ? [error] : [];
}
