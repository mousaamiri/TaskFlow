namespace TaskFlow.Application.Abstractions;

/// <summary>
/// Outcome of an operator-driven emergency second-factor reset. <see cref="RecoveryAuthorization"/> is the
/// single-use raw authorization shown once to the operator and never logged or persisted.
/// </summary>
public sealed record EmergencyRecoveryOutcome(
    bool Succeeded,
    string? RecoveryAuthorization,
    string? ErrorCode,
    string? ErrorMessage);

/// <summary>
/// Controlled CLI-only emergency recovery for a privileged account that lost every second factor. It is
/// never exposed over HTTP and always requires explicit interactive operator confirmation.
/// </summary>
public interface IEmergencyRecoveryService
{
    /// <summary>Confirms with the operator and performs the emergency reset. <paramref name="confirm"/> receives a prompt and returns true only on explicit confirmation.</summary>
    Task<EmergencyRecoveryOutcome> ExecuteAsync(
        string? email,
        string? reason,
        Func<string, bool> confirm,
        CancellationToken cancellationToken);
}
