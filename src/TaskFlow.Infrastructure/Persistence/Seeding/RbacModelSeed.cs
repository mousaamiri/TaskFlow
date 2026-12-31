using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TaskFlow.Application.Rbac;
using TaskFlow.Domain.Rbac;

namespace TaskFlow.Infrastructure.Persistence.Seeding;

internal static class RbacModelSeed
{
    public static void Apply(ModelBuilder modelBuilder)
    {
        foreach (var role in RbacCatalog.Roles)
        {
            modelBuilder.Entity<IdentityRole<Guid>>().HasData(new IdentityRole<Guid>
            {
                Id = role.Id,
                Name = role.Name,
                NormalizedName = role.Name.ToUpperInvariant(),
                ConcurrencyStamp = role.Id.ToString(),
            });
        }

        // The permission catalog and default role mappings are seeded through the migration (HasData) so
        // the migration history is the durable version marker: re-running migrations never restores a
        // mapping that an operator intentionally removed at runtime.
        modelBuilder.Entity<Permission>().HasData(
            RbacCatalog.Permissions
                .Select(permission => Permission.Create(permission.Id, permission.Code, permission.Description))
                .ToArray());

        modelBuilder.Entity<RolePermission>().HasData(
            RbacCatalog.Roles
                .SelectMany(role => RbacCatalog.CeilingFor(role.Name).Select(code =>
                {
                    RbacCatalog.TryGetPermission(code, out var permission);
                    return new RolePermission(role.Id, permission.Id);
                }))
                .ToArray());
    }
}
