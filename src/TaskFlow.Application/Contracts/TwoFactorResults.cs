namespace TaskFlow.Application.Contracts;

/// <summary>Provisioning data for an authenticator that has not been confirmed yet.</summary>
public sealed record TwoFactorSetupResult(string SharedKey, string AuthenticatorUri);

/// <summary>Confirmation that the authenticator was enabled together with the one-time recovery codes.</summary>
public sealed record TwoFactorSetupConfirmation(IReadOnlyList<string> RecoveryCodes);

/// <summary>A freshly generated replacement set of recovery codes.</summary>
public sealed record RecoveryCodesResult(IReadOnlyList<string> RecoveryCodes);

/// <summary>Result of completing mandatory enrollment: a session with 2FA proof plus the recovery codes.</summary>
public sealed record EnrollmentCompleted(SessionTokens Session, IReadOnlyList<string> RecoveryCodes);
