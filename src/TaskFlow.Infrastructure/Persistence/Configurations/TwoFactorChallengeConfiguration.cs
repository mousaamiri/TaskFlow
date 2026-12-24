using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TaskFlow.Domain.Identity;
using TaskFlow.Infrastructure.Identity;

namespace TaskFlow.Infrastructure.Persistence.Configurations;

internal sealed class TwoFactorChallengeConfiguration : IEntityTypeConfiguration<TwoFactorChallenge>
{
    public void Configure(EntityTypeBuilder<TwoFactorChallenge> builder)
    {
        builder.ToTable("TwoFactorChallenges");

        builder.HasKey(challenge => challenge.Id);
        builder.Property(challenge => challenge.Id).ValueGeneratedNever();

        builder.Property(challenge => challenge.Purpose).HasMaxLength(32).IsRequired();
        builder.Property(challenge => challenge.TokenHash)
            .HasMaxLength(TwoFactorChallenge.TokenHashLength)
            .IsRequired();
        builder.Property(challenge => challenge.CreatedAtUtc).IsRequired();
        builder.Property(challenge => challenge.ExpiresAtUtc).IsRequired();
        builder.Property(challenge => challenge.Attempts).IsRequired();
        builder.Property(challenge => challenge.MaxAttempts).IsRequired();
        builder.Property(challenge => challenge.AccessVersionSnapshot).IsRequired();
        builder.Property(challenge => challenge.SecurityStampSnapshot)
            .HasMaxLength(TwoFactorChallenge.SecurityStampSnapshotMaxLength)
            .IsRequired();
        builder.Property(challenge => challenge.ConcurrencyStamp).IsConcurrencyToken().IsRequired();

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(challenge => challenge.UserId)
            .OnDelete(DeleteBehavior.NoAction);

        builder.HasIndex(challenge => challenge.TokenHash)
            .IsUnique()
            .HasDatabaseName("IX_TwoFactorChallenges_TokenHash");
        builder.HasIndex(challenge => new { challenge.UserId, challenge.ExpiresAtUtc })
            .HasDatabaseName("IX_TwoFactorChallenges_UserId_ExpiresAtUtc");
        builder.HasIndex(challenge => challenge.ExpiresAtUtc)
            .HasDatabaseName("IX_TwoFactorChallenges_ExpiresAtUtc");
    }
}
