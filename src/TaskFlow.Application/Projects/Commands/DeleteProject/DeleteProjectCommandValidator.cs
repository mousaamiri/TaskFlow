using FluentValidation;
using TaskFlow.Application.Common;

namespace TaskFlow.Application.Projects.Commands.DeleteProject;

/// <summary>Requires the row version the caller based the deletion on before the handler runs.</summary>
public sealed class DeleteProjectCommandValidator : AbstractValidator<DeleteProjectCommand>
{
    public DeleteProjectCommandValidator()
    {
        RuleFor(command => command.ExpectedRowVersion)
            .Must(rowVersion => ProjectWritePreconditions.RequireRowVersion(rowVersion) is null)
            .WithError(ProjectWritePreconditions.MissingRowVersion);
    }
}
