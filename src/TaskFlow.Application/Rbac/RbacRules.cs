namespace TaskFlow.Application.Rbac;

/// <summary>
/// Pure, deterministic delegation and target rules. Handlers apply these after loading the current actor
/// and target state from the database, so the same rule is never re-implemented per endpoint.
/// </summary>
public static class RbacRules
{
    /// <summary>
    /// SuperAdmin (holds the SuperAdmin role) may manage any target. Every other actor (including Admin)
    /// may manage only ordinary targets that hold no privileged role.
    /// </summary>
    public static bool CanManageTarget(IEnumerable<string> actorRoles, IEnumerable<string> targetRoles)
    {
        var actor = actorRoles.ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (actor.Contains(RbacCatalog.SuperAdmin))
        {
            return true;
        }

        return !targetRoles.Any(RbacCatalog.IsPrivilegedRole);
    }

    /// <summary>
    /// A mapping change may never target a privileged role (its mappings are protected) and may never target
    /// a role the actor currently holds (that would be indirect self-elevation).
    /// </summary>
    public static bool CanEditRoleMapping(IEnumerable<string> actorRoles, string targetRoleName)
    {
        if (!RbacCatalog.TryGetRole(targetRoleName, out var targetRole))
        {
            return false;
        }

        if (targetRole.IsPrivileged)
        {
            return false;
        }

        return !actorRoles.Contains(targetRole.Name, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>A grant may only carry a known, non-administrative business permission.</summary>
    public static bool IsDelegableGrantCode(string? code) => RbacCatalog.IsBusinessCode(code);
}
