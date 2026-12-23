using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TaskFlow.Domain.Sessions;
using TaskFlow.Infrastructure.Identity;

namespace TaskFlow.Infrastructure.Persistence.Configurations;

internal sealed class RefreshTokenConfiguration : IEntityTypeConfiguration<RefreshToken>
{
    public void Configure(EntityTypeBuilder<RefreshToken> builder)
    {
        builder.ToTable("RefreshTokens", table =>
        {
            // A successor must be a different token, and only a consumed token may point at its successor.
            table.HasCheckConstraint(
                "CK_RefreshTokens_ReplacedBy_NotSelf",
                "[ReplacedById] IS NULL OR [ReplacedById] <> [Id]");
            table.HasCheckConstraint(
                "CK_RefreshTokens_ReplacedBy_Consumed",
                "[ReplacedById] IS NULL OR [ConsumedAtUtc] IS NOT NULL");
        });

        builder.HasKey(token => token.Id);
        builder.Property(token => token.Id).ValueGeneratedNever();

        builder.Property(token => token.TokenHash)
            .HasMaxLength(RefreshToken.HashLength)
            .IsFixedLength()
            .IsRequired();
        builder.Property(token => token.CreatedAtUtc).IsRequired();
        builder.Property(token => token.ExpiresAtUtc).IsRequired();
        builder.Property(token => token.ConcurrencyStamp).IsConcurrencyToken().IsRequired();

        // Composite ownership FK: a token can only belong to a session owned by the same user. NoAction keeps
        // consumption history intact so reuse detection still sees a family's tokens until explicit cleanup.
        builder.HasOne<RefreshSession>()
            .WithMany()
            .HasForeignKey(token => new { token.SessionId, token.UserId })
            .HasPrincipalKey(session => new { session.Id, session.UserId })
            .OnDelete(DeleteBehavior.NoAction);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(token => token.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        // Composite self-reference: a successor must belong to the same family. NoAction avoids a second
        // cascade path from the session FK.
        builder.HasOne<RefreshToken>()
            .WithMany()
            .HasForeignKey(token => new { token.ReplacedById, token.SessionId })
            .HasPrincipalKey(token => new { token.Id, token.SessionId })
            .OnDelete(DeleteBehavior.NoAction);

        builder.HasIndex(token => token.TokenHash)
            .IsUnique()
            .HasDatabaseName("UX_RefreshTokens_TokenHash");
        builder.HasIndex(token => new { token.SessionId, token.RevokedAtUtc })
            .HasDatabaseName("IX_RefreshTokens_SessionId_RevokedAtUtc");
        builder.HasIndex(token => token.ExpiresAtUtc)
            .HasDatabaseName("IX_RefreshTokens_ExpiresAtUtc");
        builder.HasIndex(token => token.ReplacedById)
            .IsUnique()
            .HasFilter("[ReplacedById] IS NOT NULL")
            .HasDatabaseName("UX_RefreshTokens_ReplacedById");
    }
}
