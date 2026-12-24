using TaskFlow.Application.Common;
using TaskFlow.Application.Contracts;

namespace TaskFlow.Application.Abstractions;

/// <summary>
/// Owns the second-factor flows: completing a login challenge, mandatory enrollment, optional setup,
/// recovery-code regeneration and disabling the factor. Every mutating flow runs in its own transaction
/// under the per-user application lock and writes its own audit records.
/// </summary>
public interface ITwoFactorService
{
    Task<Result<SessionTokens>> CompleteLoginAsync(
        string challengeToken, string code, CancellationToken cancellationToken);

    Task<Result<TwoFactorSetupResult>> BeginEnrollmentAsync(
        string challengeToken, string? recoveryAuthorization, CancellationToken cancellationToken);

    Task<Result<EnrollmentCompleted>> ConfirmEnrollmentAsync(
        string challengeToken, string code, CancellationToken cancellationToken);

    Task<Result<TwoFactorSetupResult>> BeginSetupAsync(
        Guid userId, string password, CancellationToken cancellationToken);

    Task<Result<TwoFactorSetupConfirmation>> ConfirmSetupAsync(
        Guid userId, string password, string code, CancellationToken cancellationToken);

    Task<Result<RecoveryCodesResult>> RegenerateRecoveryCodesAsync(
        Guid userId, string password, CancellationToken cancellationToken);

    Task<Result> DisableAsync(
        Guid userId, string password, string code, CancellationToken cancellationToken);
}
