using TaskFlow.Application.Rbac;

namespace TaskFlow.Infrastructure.Rbac;

/// <summary>
/// Production step-up assurance. Phase 06 has no verified step-up/2FA mechanism, so every privileged
/// operation that requires assurance stays closed until Phase 10 supplies a real implementation.
/// </summary>
internal sealed class DenyAllPrivilegedAssurance : IPrivilegedAssurance
{
    public Task<bool> HasVerifiedStepUpAsync(Guid actorId, CancellationToken cancellationToken) =>
        Task.FromResult(false);
}
