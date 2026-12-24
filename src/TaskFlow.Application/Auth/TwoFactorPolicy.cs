using TaskFlow.Application.Rbac;

namespace TaskFlow.Application.Auth;

/// <summary>
/// Decides whether a user must present a second factor. Privileged roles (SuperAdmin, Admin) are mandatory;
/// every other role is optional. The decision is always made from live role membership, never a token claim.
/// </summary>
public static class TwoFactorPolicy
{
    public static bool IsMandatory(IEnumerable<string> roles) => roles.Any(RbacCatalog.IsPrivilegedRole);
}
