using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TaskFlow.Infrastructure.Identity;

namespace TaskFlow.Infrastructure.Persistence.Configurations;

internal sealed class ApplicationUserConfiguration : IEntityTypeConfiguration<ApplicationUser>
{
    public void Configure(EntityTypeBuilder<ApplicationUser> builder)
    {
        builder.HasIndex(user => user.NormalizedEmail)
            .HasDatabaseName("EmailIndex").IsUnique();
        builder.Property(user => user.AccessVersion)
            .HasDefaultValue(ApplicationUser.InitialAccessVersion)
            .IsRequired();
        builder.Property(user => user.PendingAuthenticatorKey)
            .HasMaxLength(ApplicationUser.PendingAuthenticatorKeyMaxLength);
        builder.Property(user => user.LastAcceptedTwoFactorCodeHash).HasMaxLength(32);
        builder.Property(user => user.LastAcceptedTwoFactorCodeHashes)
            .HasMaxLength(ApplicationUser.ReplayRingMaxLength);
        builder.Property(user => user.TwoFactorRecoveryAuthorizationHash).HasMaxLength(32);
    }
}
