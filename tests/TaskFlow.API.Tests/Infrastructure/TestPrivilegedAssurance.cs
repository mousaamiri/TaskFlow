using TaskFlow.Application.Rbac;

namespace TaskFlow.API.Tests.Infrastructure;

/// <summary>
/// Test-only step-up assurance adapter. It marks specific test users as step-up verified so the real
/// authentication and permission checks still run; production keeps the deny-all implementation.
/// </summary>
internal sealed class TestPrivilegedAssurance : IPrivilegedAssurance
{
    public HashSet<Guid> VerifiedUsers { get; } = [];

    public Task<bool> HasVerifiedStepUpAsync(Guid actorId, CancellationToken cancellationToken) =>
        Task.FromResult(VerifiedUsers.Contains(actorId));
}
