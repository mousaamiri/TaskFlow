namespace TaskFlow.Application.Rbac;

/// <summary>
/// Abstraction over strong-authentication (step-up / 2FA) assurance for privileged operations. Phase 06 has
/// no step-up mechanism yet, so the production implementation always denies; tests may supply a verified
/// test-only adapter that still runs the real authentication and permission checks.
/// </summary>
public interface IPrivilegedAssurance
{
    Task<bool> HasVerifiedStepUpAsync(Guid actorId, CancellationToken cancellationToken);
}
