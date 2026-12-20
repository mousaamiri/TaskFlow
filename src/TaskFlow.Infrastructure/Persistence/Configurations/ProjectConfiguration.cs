using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TaskFlow.Domain.Projects;

namespace TaskFlow.Infrastructure.Persistence.Configurations;

internal sealed class ProjectConfiguration : IEntityTypeConfiguration<Project>
{
    public void Configure(EntityTypeBuilder<Project> builder)
    {
        builder.ToTable("Projects");

        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();

        builder.Property(p => p.Name)
            .HasConversion(n => n.Value, v => ProjectName.Create(v))
            .HasMaxLength(ProjectName.MaxLength)
            .IsRequired();

        builder.Property(p => p.Description).HasMaxLength(Project.MaxDescriptionLength);

        builder.Property(p => p.CreatedAtUtc).IsRequired();

        builder.Property(p => p.RowVersion).IsRowVersion();

        builder.HasIndex(p => new { p.CreatedAtUtc, p.Id });
    }
}
