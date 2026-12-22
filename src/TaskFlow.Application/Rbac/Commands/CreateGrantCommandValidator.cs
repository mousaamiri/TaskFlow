using FluentValidation;

namespace TaskFlow.Application.Rbac.Commands;

public sealed class CreateGrantCommandValidator : AbstractValidator<CreateGrantCommand>
{
    public CreateGrantCommandValidator()
    {
        RuleFor(command => command.PermissionCode)
            .NotEmpty().WithErrorCode("grant.permission.required")
            .WithMessage("A permission code is required.");

        RuleFor(command => command.Reason)
            .NotEmpty().WithErrorCode("grant.reason.required")
            .WithMessage("A reason is required for an exceptional grant.")
            .MaximumLength(500).WithErrorCode("grant.reason.too_long")
            .WithMessage("Grant reason must not exceed 500 characters.");

        RuleFor(command => command.ExpiresAtUtc)
            .NotNull().WithErrorCode("grant.expiry.required")
            .WithMessage("An expiry timestamp is required.");
    }
}
