using FluentValidation;

namespace TaskFlow.Application.Auth;

/// <summary>
/// Shared rules for the account requests. Every failure keeps the single public
/// <c>auth.invalid_request</c> code so callers cannot probe which field or account shape was rejected.
/// </summary>
internal static class AuthValidationRules
{
    private const string InvalidRequestCode = "auth.invalid_request";
    private const string InvalidRequestMessage = "Invalid account request.";

    internal static IRuleBuilderOptions<T, string> ValidEmail<T>(this IRuleBuilderInitial<T, string> rule)
        where T : AuthCommand =>
        rule.Cascade(CascadeMode.Stop)
            .NotEmpty().Invalid()
            .MaximumLength(256).Invalid()
            .EmailAddress().Invalid()
            .Must(value => !value.Any(char.IsWhiteSpace)).Invalid();

    internal static IRuleBuilderOptions<T, string> RequiredText<T>(
        this IRuleBuilderInitial<T, string> rule,
        int maxLength)
        where T : AuthCommand =>
        rule.Cascade(CascadeMode.Stop)
            .NotEmpty().Invalid()
            .MaximumLength(maxLength).Invalid();

    internal static IRuleBuilderOptions<T, string> RequiredLength<T>(
        this IRuleBuilderInitial<T, string> rule,
        int min,
        int max)
        where T : AuthCommand =>
        rule.Cascade(CascadeMode.Stop)
            .NotEmpty().Invalid()
            .Length(min, max).Invalid();

    internal static IRuleBuilderOptions<T, string?> OptionalText<T>(
        this IRuleBuilderInitial<T, string?> rule,
        int maxLength)
        where T : AuthCommand =>
        rule.MaximumLength(maxLength).Invalid();

    private static IRuleBuilderOptions<T, TProperty> Invalid<T, TProperty>(
        this IRuleBuilderOptions<T, TProperty> rule) =>
        rule.WithMessage(InvalidRequestMessage).WithErrorCode(InvalidRequestCode);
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
