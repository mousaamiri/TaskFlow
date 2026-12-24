namespace TaskFlow.API.Contracts;

/// <summary>
/// Two-step login challenge. <see cref="Status"/> is <c>requiresTwoFactor</c> when the account already has an
/// authenticator and <c>requiresEnrollment</c> when a privileged account still needs to enroll one.
/// </summary>
public sealed record TwoFactorChallengeResponse(
    string Status,
    string ChallengeToken,
    DateTimeOffset ExpiresAtUtc);

public sealed record TwoFactorChallengeRequest(string? ChallengeToken, string? Code);

public sealed record BeginTwoFactorEnrollmentRequest(string? ChallengeToken, string? RecoveryAuthorization);

public sealed record TwoFactorSetupResponse(string SharedKey, string AuthenticatorUri);

public sealed record BeginTwoFactorSetupRequest(string? Password);

public sealed record ConfirmTwoFactorSetupRequest(string? Password, string? Code);

public sealed record RecoveryCodesResponse(IReadOnlyList<string> RecoveryCodes);

public sealed record RegenerateRecoveryCodesRequest(string? Password);

public sealed record DisableTwoFactorRequest(string? Password, string? Code);

public sealed record TwoFactorEnrollmentResponse(
    string AccessToken,
    string TokenType,
    DateTimeOffset ExpiresAtUtc,
    string Status,
    IReadOnlyList<string> RecoveryCodes);
