using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TaskFlow.Domain.Sessions;
using TaskFlow.Infrastructure.Identity;

namespace TaskFlow.Infrastructure.Persistence.Configurations;

internal sealed class RefreshSessionConfiguration : IEntityTypeConfiguration<RefreshSession>
{
    public void Configure(EntityTypeBuilder<RefreshSession> builder)
    {
        builder.ToTable("RefreshSessions");

        builder.HasKey(session => session.Id);
        builder.Property(session => session.Id).ValueGeneratedNever();

        builder.Property(session => session.AccessVersionAtLogin).IsRequired();
        builder.Property(session => session.TwoFactorVerifiedAtLogin).HasDefaultValue(false).IsRequired();
        builder.Property(session => session.CreatedAtUtc).IsRequired();
        builder.Property(session => session.ExpiresAtUtc).IsRequired();
        builder.Property(session => session.RevocationReason)
            .HasMaxLength(RefreshSession.MaxRevocationReasonLength);
        builder.Property(session => session.ConcurrencyStamp).IsConcurrencyToken().IsRequired();

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(session => session.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        // Alternate key (Id, UserId) lets the token table enforce ownership with a composite foreign key.
        builder.HasAlternateKey(session => new { session.Id, session.UserId });

        builder.HasIndex(session => new { session.UserId, session.RevokedAtUtc })
            .HasDatabaseName("IX_RefreshSessions_UserId_RevokedAtUtc");
        builder.HasIndex(session => session.ExpiresAtUtc)
            .HasDatabaseName("IX_RefreshSessions_ExpiresAtUtc");
    }
}
