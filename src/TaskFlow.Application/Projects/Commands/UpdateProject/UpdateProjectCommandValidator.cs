using FluentValidation;
using TaskFlow.Application.Common;

namespace TaskFlow.Application.Projects.Commands.UpdateProject;

/// <summary>Requires the row version the caller based the change on before the handler runs.</summary>
public sealed class UpdateProjectCommandValidator : AbstractValidator<UpdateProjectCommand>
{
    public UpdateProjectCommandValidator()
    {
        RuleFor(command => command.ExpectedRowVersion)
            .Must(rowVersion => ProjectWritePreconditions.RequireRowVersion(rowVersion) is null)
            .WithError(ProjectWritePreconditions.MissingRowVersion);
    }
}
