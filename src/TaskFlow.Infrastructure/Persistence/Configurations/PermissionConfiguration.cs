using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TaskFlow.Domain.Rbac;

namespace TaskFlow.Infrastructure.Persistence.Configurations;

internal sealed class PermissionConfiguration : IEntityTypeConfiguration<Permission>
{
    public void Configure(EntityTypeBuilder<Permission> builder)
    {
        builder.ToTable("Permissions");

        builder.HasKey(permission => permission.Id);
        builder.Property(permission => permission.Id).ValueGeneratedNever();

        builder.Property(permission => permission.Code)
            .HasMaxLength(Permission.MaxCodeLength)
            .IsRequired();

        builder.Property(permission => permission.Description)
            .HasMaxLength(Permission.MaxDescriptionLength)
            .IsRequired();

        builder.HasIndex(permission => permission.Code)
            .IsUnique()
            .HasDatabaseName("IX_Permissions_Code");
    }
}
