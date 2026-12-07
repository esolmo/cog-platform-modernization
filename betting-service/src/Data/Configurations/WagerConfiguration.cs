using BettingService.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BettingService.Data.Configurations;

public class WagerConfiguration : IEntityTypeConfiguration<Wager>
{
    public void Configure(EntityTypeBuilder<Wager> builder)
    {
        builder.ToTable("Wagers");
        builder.HasKey(w => w.Id);

        builder.Property(w => w.RiskAmount).HasColumnType("decimal(18,2)");
        builder.Property(w => w.WinAmount).HasColumnType("decimal(18,2)");
        builder.Property(w => w.ActualPayout).HasColumnType("decimal(18,2)");
        builder.Property(w => w.TicketNumber).HasMaxLength(50);
        builder.Property(w => w.Notes).HasMaxLength(500);
        builder.Property(w => w.IdempotencyKey).HasMaxLength(100);
        builder.Property(w => w.CustomerLoginName).HasMaxLength(100).IsRequired();
        builder.Property(w => w.GradedBy).HasMaxLength(100);
        builder.Property(w => w.PlacedBy).HasMaxLength(100);

        // The teaser's terms as accepted, one JSON column (null for other wager types).
        builder.OwnsOne(w => w.Teaser, teaser =>
        {
            teaser.ToJson("TeaserTerms");
            teaser.OwnsMany(t => t.PayCard);
        });

        builder.HasIndex(w => w.IdempotencyKey).IsUnique().HasFilter("[IdempotencyKey] IS NOT NULL");
        // CustomerId/AgentId are accounts-service ids: indexed, but no foreign keys (finding #20).
        builder.HasIndex(w => w.CustomerId);
        builder.HasIndex(w => new { w.AgentId, w.Status });
        builder.HasIndex(w => w.CreatedAt);

        builder.HasMany(w => w.Items)
            .WithOne(i => i.Wager)
            .HasForeignKey(i => i.WagerId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
