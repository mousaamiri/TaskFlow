using TaskFlow.Domain.Common;

namespace TaskFlow.Domain.Rbac;

/// <summary>The explicit mapping of one managed role to one permission.</summary>
public sealed class RolePermission
{
    // Required by EF Core.
    private RolePermission()
    {
    }

    public RolePermission(Guid roleId, Guid permissionId)
    {
        if (roleId == Guid.Empty)
        {
            throw new DomainException("role_permission.role.empty", "Role must not be empty.");
        }

        if (permissionId == Guid.Empty)
        {
            throw new DomainException("role_permission.permission.empty", "Permission must not be empty.");
        }

        RoleId = roleId;
        PermissionId = permissionId;
    }

    public Guid RoleId { get; private set; }

    public Guid PermissionId { get; private set; }
}
