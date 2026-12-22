using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TaskFlow.Domain.Projects;
using TaskFlow.Domain.Tasks;
using TaskFlow.Infrastructure.Identity;

namespace TaskFlow.Infrastructure.Persistence.Configurations;

internal sealed class TaskItemConfiguration : IEntityTypeConfiguration<TaskItem>
{
    public void Configure(EntityTypeBuilder<TaskItem> builder)
    {
        builder.ToTable("TaskItems");

        builder.HasKey(task => task.Id);
        builder.Property(task => task.Id).ValueGeneratedNever();

        builder.Property(task => task.ProjectId).IsRequired();
        builder.Property(task => task.Title).HasMaxLength(TaskItem.MaxTitleLength).IsRequired();
        builder.Property(task => task.Description).HasMaxLength(TaskItem.MaxDescriptionLength);
        builder.Property(task => task.Status)
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();
        builder.Property(task => task.CreatedBy).IsRequired();
        builder.Property(task => task.CreatedAtUtc).IsRequired();
        builder.Property(task => task.UpdatedAtUtc).IsRequired();
        builder.Property(task => task.LastReopenReason).HasMaxLength(TaskItem.MaxReopenReasonLength);
        builder.Property(task => task.RowVersion).IsRowVersion();

        builder.HasOne<Project>()
            .WithMany()
            .HasForeignKey(task => task.ProjectId)
            .OnDelete(DeleteBehavior.Restrict);

        // Composite FK to the same project's membership. When AssigneeId is null SQL Server does not
        // enforce the composite key (MATCH SIMPLE); active membership is checked separately in the use case.
        builder.HasOne<ProjectMember>()
            .WithMany()
            .HasForeignKey(task => new { task.ProjectId, task.AssigneeId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(task => task.CreatedBy)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(task => new { task.ProjectId, task.AssigneeId, task.Status });
        builder.HasIndex(task => new { task.ProjectId, task.CreatedAtUtc, task.Id });
    }
}
