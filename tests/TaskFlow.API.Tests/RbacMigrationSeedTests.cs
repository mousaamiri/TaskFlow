using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow.API.Tests.Infrastructure;
using TaskFlow.Application.Rbac;
using TaskFlow.Domain.Rbac;
using TaskFlow.Infrastructure.Persistence;

namespace TaskFlow.API.Tests;

[Collection(SqlCollection.Name)]
public sealed class RbacMigrationSeedTests(TaskFlowApiFactory factory)
{
    [Fact]
    public async Task Seed_contains_roles_permissions_and_default_mappings()
    {
        await factory.ResetRbacDefaultsAsync();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();

        var roles = await db.Roles.AsNoTracking().ToListAsync();
        var managedRoles = roles.Where(role => RbacCatalog.TryGetRole(role.Name, out _)).ToArray();
        Assert.Equal(6, managedRoles.Length);

        var permissions = await db.Permissions.AsNoTracking().ToListAsync();
        var catalogPermissions = permissions.Where(permission => RbacCatalog.TryGetPermission(permission.Code, out _)).ToArray();
        Assert.Equal(15, catalogPermissions.Length);

        var mappings = await db.RolePermissions.AsNoTracking().ToListAsync();
        var expectedMappings = RbacCatalog.Roles.Sum(role => RbacCatalog.CeilingFor(role.Name).Count);
        Assert.Equal(29, expectedMappings);
        Assert.Equal(expectedMappings, mappings.Count);

        var permissionCodeById = permissions.ToDictionary(permission => permission.Id, permission => permission.Code);
        foreach (var mapping in mappings)
        {
            var role = RbacCatalog.Roles.Single(role => role.Id == mapping.RoleId);
            Assert.True(RbacCatalog.IsWithinCeiling(role.Name, permissionCodeById[mapping.PermissionId]));
        }
    }

    [Fact]
    public async Task Rerunning_migrations_does_not_restore_an_intentionally_removed_mapping()
    {
        await factory.ResetRbacDefaultsAsync();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        var viewerId = RbacApi.RoleId("Viewer");
        var projectsReadId = RbacApi.PermissionId(PermissionCodes.ProjectsRead);

        await db.RolePermissions
            .Where(mapping => mapping.RoleId == viewerId && mapping.PermissionId == projectsReadId)
            .ExecuteDeleteAsync();

        await db.Database.MigrateAsync();

        var stillMissing = !await db.RolePermissions
            .AnyAsync(mapping => mapping.RoleId == viewerId && mapping.PermissionId == projectsReadId);
        Assert.True(stillMissing);

        await factory.ResetRbacDefaultsAsync();
    }

    [Fact]
    public async Task Filtered_unique_index_prevents_two_open_grants_for_the_same_user_and_permission()
    {
        await factory.ResetRbacDefaultsAsync();
        var user = await TestUsers.CreateAsync(factory);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        var permissionId = RbacApi.PermissionId(PermissionCodes.ProjectsCreate);
        var now = DateTimeOffset.UtcNow;

        db.UserPermissions.Add(UserPermission.Create(
            Guid.NewGuid(), user.Id, permissionId, Guid.NewGuid(), "first", now, now.AddHours(1)));
        await db.SaveChangesAsync();

        db.UserPermissions.Add(UserPermission.Create(
            Guid.NewGuid(), user.Id, permissionId, Guid.NewGuid(), "second", now, now.AddHours(1)));
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());

        db.ChangeTracker.Clear();
        await factory.ResetRbacDefaultsAsync();
    }
}
