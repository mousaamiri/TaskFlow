using FluentValidation;

namespace TaskFlow.Application.Auth;

/// <summary>
/// Shared rules for the account requests. Every failure keeps the single public
/// <c>auth.invalid_request</c> code so callers cannot probe which field or account shape was rejected.
/// </summary>
internal static class AuthValidationRules
{
    private const string InvalidRequestCode = "auth.invalid_request";

    internal static IRuleBuilderOptions<T, string> ValidEmail<T>(this IRuleBuilderInitial<T, string> rule)
        where T : AuthCommand =>
        rule.Cascade(CascadeMode.Stop)
            .NotEmpty()
                .WithMessage("Email is required.")
                .WithErrorCode(InvalidRequestCode)
            .MaximumLength(256)
                .WithMessage("Email must not exceed 256 characters.")
                .WithErrorCode(InvalidRequestCode)
            .EmailAddress()
                .WithMessage("Email format is invalid.")
                .WithErrorCode(InvalidRequestCode)
            .Must(value => !value.Any(char.IsWhiteSpace))
                .WithMessage("Email must not contain whitespace.")
                .WithErrorCode(InvalidRequestCode);

    internal static IRuleBuilderOptions<T, string> RequiredText<T>(
            this IRuleBuilderInitial<T, string> rule,
            int maxLength)
            where T : AuthCommand =>
            rule.Cascade(CascadeMode.Stop)
                .NotEmpty()
                    .WithMessage("This field is required.")
                    .WithErrorCode(InvalidRequestCode)
                .MaximumLength(maxLength)
                    .WithMessage($"This field must not exceed {maxLength} characters.")
                    .WithErrorCode(InvalidRequestCode);

    internal static IRuleBuilderOptions<T, string> RequiredLength<T>(
         this IRuleBuilderInitial<T, string> rule,
         int min,
         int max)
         where T : AuthCommand =>
         rule.Cascade(CascadeMode.Stop)
             .NotEmpty()
                 .WithMessage("This field is required.")
                 .WithErrorCode(InvalidRequestCode)
             .Length(min, max)
                 .WithMessage($"This field must be between {min} and {max} characters.")
                 .WithErrorCode(InvalidRequestCode);

    internal static IRuleBuilderOptions<T, string?> OptionalText<T>(
           this IRuleBuilderInitial<T, string?> rule,
           int maxLength)
           where T : AuthCommand =>
           rule.MaximumLength(maxLength)
               .WithMessage($"This field must not exceed {maxLength} characters.")
               .WithErrorCode(InvalidRequestCode);

}

public sealed class RegisterValidator : AbstractValidator<Register>
{
    public RegisterValidator()
    {
        RuleFor(command => command.Email).ValidEmail();
        RuleFor(command => command.DisplayName).RequiredText(100);
        RuleFor(command => command.Department).OptionalText(100);
        RuleFor(command => command.Password).RequiredLength(12, 256);
    }
}

public sealed class LoginValidator : AbstractValidator<Login>
{
    public LoginValidator()
    {
        RuleFor(command => command.Email).ValidEmail();
        RuleFor(command => command.Password).RequiredText(256);
    }
}

public sealed class ConfirmEmailValidator : AbstractValidator<ConfirmEmail>
{
    public ConfirmEmailValidator()
    {
        RuleFor(command => command.Email).ValidEmail();
        RuleFor(command => command.Token).RequiredText(4096);
    }
}

public sealed class ResendConfirmationValidator : AbstractValidator<ResendConfirmation>
{
    public ResendConfirmationValidator()
    {
        RuleFor(command => command.Email).ValidEmail();
    }
}

public sealed class ForgotPasswordValidator : AbstractValidator<ForgotPassword>
{
    public ForgotPasswordValidator()
    {
        RuleFor(command => command.Email).ValidEmail();
    }
}

public sealed class ResetPasswordValidator : AbstractValidator<ResetPassword>
{
    public ResetPasswordValidator()
    {
        RuleFor(command => command.Email).ValidEmail();
        RuleFor(command => command.Token).RequiredText(4096);
        RuleFor(command => command.NewPassword).RequiredLength(12, 256);
    }
}
