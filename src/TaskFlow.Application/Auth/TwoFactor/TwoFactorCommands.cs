using FluentValidation;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Contracts;

namespace TaskFlow.Application.Auth;

/// <summary>Completes a two-step login challenge with a TOTP or recovery code.</summary>
public sealed record CompleteTwoFactorLogin : ICommand<SessionTokens>
{
    public required string ChallengeToken { get; init; }
    public required string Code { get; init; }
}

/// <summary>Starts mandatory enrollment for a privileged account that has no authenticator yet.</summary>
public sealed record BeginTwoFactorEnrollment : ICommand<TwoFactorSetupResult>
{
    public required string ChallengeToken { get; init; }
    public string? RecoveryAuthorization { get; init; }
}

/// <summary>Confirms mandatory enrollment by proving ownership of the authenticator.</summary>
public sealed record ConfirmTwoFactorEnrollment : ICommand<EnrollmentCompleted>
{
    public required string ChallengeToken { get; init; }
    public required string Code { get; init; }
}

/// <summary>Starts optional authenticator setup for an authenticated user.</summary>
public sealed record BeginTwoFactorSetup : ICommand<TwoFactorSetupResult>
{
    public required Guid UserId { get; init; }
    public required string Password { get; init; }
}

/// <summary>Confirms optional authenticator setup and returns the one-time recovery codes.</summary>
public sealed record ConfirmTwoFactorSetup : ICommand<TwoFactorSetupConfirmation>
{
    public required Guid UserId { get; init; }
    public required string Password { get; init; }
    public required string Code { get; init; }
}

/// <summary>Replaces the full set of recovery codes after re-entering the password.</summary>
public sealed record RegenerateRecoveryCodes : ICommand<RecoveryCodesResult>
{
    public required Guid UserId { get; init; }
    public required string Password { get; init; }
}

/// <summary>Disables the second factor for an account that is not subject to the mandatory policy.</summary>
public sealed record DisableTwoFactor : ICommand
{
    public required Guid UserId { get; init; }
    public required string Password { get; init; }
    public required string Code { get; init; }
}

internal static class TwoFactorValidationRules
{
    private const string InvalidRequestCode = "auth.invalid_request";

    internal static IRuleBuilderOptions<T, string> RequiredTwoFactorText<T>(
        this IRuleBuilderInitial<T, string> rule, int maxLength) =>
        rule.Cascade(CascadeMode.Stop)
            .NotEmpty()
                .WithMessage("This field is required.")
                .WithErrorCode(InvalidRequestCode)
            .MaximumLength(maxLength)
                .WithMessage($"This field must not exceed {maxLength} characters.")
                .WithErrorCode(InvalidRequestCode);

    internal static IRuleBuilderOptions<T, string?> OptionalTwoFactorText<T>(
        this IRuleBuilderInitial<T, string?> rule, int maxLength) =>
        rule.MaximumLength(maxLength)
            .WithMessage($"This field must not exceed {maxLength} characters.")
            .WithErrorCode(InvalidRequestCode);
}

public sealed class CompleteTwoFactorLoginValidator : AbstractValidator<CompleteTwoFactorLogin>
{
    public CompleteTwoFactorLoginValidator()
    {
        RuleFor(command => command.ChallengeToken).RequiredTwoFactorText(256);
        RuleFor(command => command.Code).RequiredTwoFactorText(64);
    }
}

public sealed class BeginTwoFactorEnrollmentValidator : AbstractValidator<BeginTwoFactorEnrollment>
{
    public BeginTwoFactorEnrollmentValidator()
    {
        RuleFor(command => command.ChallengeToken).RequiredTwoFactorText(256);
        RuleFor(command => command.RecoveryAuthorization).OptionalTwoFactorText(256);
    }
}

public sealed class ConfirmTwoFactorEnrollmentValidator : AbstractValidator<ConfirmTwoFactorEnrollment>
{
    public ConfirmTwoFactorEnrollmentValidator()
    {
        RuleFor(command => command.ChallengeToken).RequiredTwoFactorText(256);
        RuleFor(command => command.Code).RequiredTwoFactorText(64);
    }
}

public sealed class BeginTwoFactorSetupValidator : AbstractValidator<BeginTwoFactorSetup>
{
    public BeginTwoFactorSetupValidator()
    {
        RuleFor(command => command.Password).RequiredTwoFactorText(256);
    }
}

public sealed class ConfirmTwoFactorSetupValidator : AbstractValidator<ConfirmTwoFactorSetup>
{
    public ConfirmTwoFactorSetupValidator()
    {
        RuleFor(command => command.Password).RequiredTwoFactorText(256);
        RuleFor(command => command.Code).RequiredTwoFactorText(64);
    }
}

public sealed class RegenerateRecoveryCodesValidator : AbstractValidator<RegenerateRecoveryCodes>
{
    public RegenerateRecoveryCodesValidator()
    {
        RuleFor(command => command.Password).RequiredTwoFactorText(256);
    }
}

public sealed class DisableTwoFactorValidator : AbstractValidator<DisableTwoFactor>
{
    public DisableTwoFactorValidator()
    {
        RuleFor(command => command.Password).RequiredTwoFactorText(256);
        RuleFor(command => command.Code).RequiredTwoFactorText(64);
    }
}
