using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TaskFlow.Domain.Audit;
using TaskFlow.Infrastructure.Identity;

namespace TaskFlow.Infrastructure.Persistence.Configurations;

internal sealed class AuditLogConfiguration : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> builder)
    {
        builder.ToTable("AuditLogs");

        builder.HasKey(log => log.Id);
        builder.Property(log => log.Id).ValueGeneratedOnAdd().HasColumnType("bigint");

        builder.Property(log => log.ActorId);
        builder.Property(log => log.Action).HasMaxLength(AuditLog.ActionMaxLength).IsRequired();
        builder.Property(log => log.ResourceType).HasMaxLength(AuditLog.ResourceTypeMaxLength).IsRequired();
        builder.Property(log => log.ResourceId).HasMaxLength(AuditLog.ResourceIdMaxLength).IsRequired();
        builder.Property(log => log.Outcome).HasMaxLength(AuditLog.OutcomeMaxLength).IsRequired();
        builder.Property(log => log.OccurredAtUtc).IsRequired();
        builder.Property(log => log.TraceId).HasMaxLength(AuditLog.TraceIdMaxLength).IsRequired();

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(log => log.ActorId)
            .OnDelete(DeleteBehavior.NoAction);

        builder.HasIndex(log => new { log.ResourceType, log.ResourceId, log.OccurredAtUtc })
            .HasDatabaseName("IX_AuditLogs_ResourceType_ResourceId_OccurredAtUtc");
        builder.HasIndex(log => new { log.ActorId, log.OccurredAtUtc })
            .HasDatabaseName("IX_AuditLogs_ActorId_OccurredAtUtc");
        builder.HasIndex(log => new { log.Action, log.OccurredAtUtc })
            .HasDatabaseName("IX_AuditLogs_Action_OccurredAtUtc");
    }
}
