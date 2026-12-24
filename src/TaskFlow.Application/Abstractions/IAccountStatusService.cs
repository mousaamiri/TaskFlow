using TaskFlow.Application.Common;

namespace TaskFlow.Application.Abstractions;

/// <summary>
/// Authoritative account-status mutation. Changing account eligibility must invalidate previously issued
/// tokens, so the status change and access-version increment happen in one atomic database statement.
/// </summary>
public interface IAccountStatusService
{
    Task<Result> SetActiveAsync(
        Guid userId,
        bool isActive,
        CancellationToken cancellationToken,
        Guid? actorId = null);
}
