using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using TaskFlow.Application.Rbac;
using TaskFlow.Domain.Audit;
using TaskFlow.Domain.Identity;
using TaskFlow.Domain.Projects;
using TaskFlow.Domain.Rbac;
using TaskFlow.Domain.Sessions;
using TaskFlow.Domain.Tasks;
using TaskFlow.Domain.Users;
using TaskFlow.Infrastructure.Identity;

namespace TaskFlow.Infrastructure.Persistence;

public sealed class TaskFlowDbContext(DbContextOptions<TaskFlowDbContext> options) : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>(options)
{
    public DbSet<Project> Projects => Set<Project>();

    public DbSet<ProjectMember> ProjectMembers => Set<ProjectMember>();

    public DbSet<TaskItem> TaskItems => Set<TaskItem>();

    public DbSet<Permission> Permissions => Set<Permission>();

    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();

    public DbSet<UserPermission> UserPermissions => Set<UserPermission>();

    public DbSet<RefreshSession> RefreshSessions => Set<RefreshSession>();

    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    public DbSet<TwoFactorChallenge> TwoFactorChallenges => Set<TwoFactorChallenge>();

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        base.OnConfiguring(optionsBuilder);
        optionsBuilder.AddInterceptors(new AuditLogSaveChangesInterceptor());
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.Entity<ApplicationUser>().HasIndex(x => x.NormalizedEmail)
            .HasDatabaseName("EmailIndex").IsUnique();
        modelBuilder.Entity<ApplicationUser>().Property(x => x.AccessVersion)
            .HasDefaultValue(ApplicationUser.InitialAccessVersion)
            .IsRequired();
        modelBuilder.Entity<ApplicationUser>(user =>
        {
            user.Property(x => x.PendingAuthenticatorKey)
                .HasMaxLength(ApplicationUser.PendingAuthenticatorKeyMaxLength);
            user.Property(x => x.LastAcceptedTwoFactorCodeHash).HasMaxLength(32);
            user.Property(x => x.LastAcceptedTwoFactorCodeHashes)
                .HasMaxLength(ApplicationUser.ReplayRingMaxLength);
            user.Property(x => x.TwoFactorRecoveryAuthorizationHash).HasMaxLength(32);
        });
        modelBuilder.Entity<UserProfile>(profile =>
        {
            profile.ToTable("UserProfiles");
            profile.HasKey(x => x.UserId);
            profile.Property(x => x.DisplayName).HasMaxLength(100);
            profile.Property(x => x.Department).HasMaxLength(100);
            profile.HasOne<ApplicationUser>().WithOne().HasForeignKey<UserProfile>(x => x.UserId);
        });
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

        modelBuilder.ApplyConfigurationsFromAssembly(typeof(TaskFlowDbContext).Assembly);
    }
}
