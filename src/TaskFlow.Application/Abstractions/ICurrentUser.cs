using TaskFlow.Application.Contracts;

namespace TaskFlow.Application.Abstractions;

/// <summary>
/// Read-only view of the authenticated caller built from the validated JWT principal. Application
/// handlers depend on this abstraction instead of HttpContext or UserManager.
/// </summary>
public interface ICurrentUser
{
    bool IsAuthenticated { get; }
    Guid? UserId { get; }
    string? UserName { get; }
    IReadOnlyCollection<string> Roles { get; }
    IReadOnlyCollection<UserClaim> Claims { get; }
}
