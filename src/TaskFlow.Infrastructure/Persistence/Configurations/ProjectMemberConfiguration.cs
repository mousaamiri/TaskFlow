using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TaskFlow.Domain.Projects;
using TaskFlow.Infrastructure.Identity;

namespace TaskFlow.Infrastructure.Persistence.Configurations;

internal sealed class ProjectMemberConfiguration : IEntityTypeConfiguration<ProjectMember>
{
    public void Configure(EntityTypeBuilder<ProjectMember> builder)
    {
        builder.ToTable("ProjectMembers");

        builder.HasKey(member => new { member.ProjectId, member.UserId });

        builder.Property(member => member.Responsibility)
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(member => member.IsActive).IsRequired();
        builder.Property(member => member.JoinedAtUtc).IsRequired();
        builder.Property(member => member.RowVersion).IsRowVersion();

        // Membership belongs to the project: deleting a project with no business dependencies removes its
        // membership rows. Task history never cascades (see TaskItemConfiguration).
        builder.HasOne<Project>()
            .WithMany()
            .HasForeignKey(member => member.ProjectId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(member => member.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(member => new { member.UserId, member.IsActive, member.ProjectId });
    }
}
