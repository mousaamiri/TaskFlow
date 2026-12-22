using TaskFlow.Application.Contracts;

namespace TaskFlow.Application.Abstractions;

/// <summary>
/// Loads the approved claim set for an Identity user from all trusted sources. Implementations live in
/// Infrastructure because they depend on Identity's UserManager and RoleManager.
/// </summary>
public interface IUserClaimsProvider
{
    Task<UserClaims> GetApprovedClaimsAsync(Guid userId, CancellationToken cancellationToken);
}
