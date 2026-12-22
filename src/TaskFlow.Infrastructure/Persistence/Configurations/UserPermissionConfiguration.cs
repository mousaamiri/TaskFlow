using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TaskFlow.Domain.Rbac;
using TaskFlow.Infrastructure.Identity;

namespace TaskFlow.Infrastructure.Persistence.Configurations;

internal sealed class UserPermissionConfiguration : IEntityTypeConfiguration<UserPermission>
{
    public void Configure(EntityTypeBuilder<UserPermission> builder)
    {
        builder.ToTable("UserPermissions");

        builder.HasKey(grant => grant.Id);
        builder.Property(grant => grant.Id).ValueGeneratedNever();

        builder.Property(grant => grant.Reason)
            .HasMaxLength(UserPermission.MaxReasonLength)
            .IsRequired();

        builder.Property(grant => grant.GrantedAtUtc).IsRequired();
        builder.Property(grant => grant.ExpiresAtUtc).IsRequired();

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(grant => grant.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Permission>()
            .WithMany()
            .HasForeignKey(grant => grant.PermissionId)
            .OnDelete(DeleteBehavior.Restrict);

        // At most one open (unrevoked) grant per user and permission. The predicate never references the
        // current time, so an expired-but-open row still occupies the slot until it is closed.
        builder.HasIndex(grant => new { grant.UserId, grant.PermissionId })
            .IsUnique()
            .HasFilter("[RevokedAtUtc] IS NULL")
            .HasDatabaseName("IX_UserPermissions_UserId_PermissionId_Active");

        builder.HasIndex(grant => new { grant.UserId, grant.RevokedAtUtc })
            .HasDatabaseName("IX_UserPermissions_UserId_RevokedAtUtc");
    }
}
