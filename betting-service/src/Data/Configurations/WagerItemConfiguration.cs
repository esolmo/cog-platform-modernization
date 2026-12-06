using BettingService.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BettingService.Data.Configurations;

public class WagerItemConfiguration : IEntityTypeConfiguration<WagerItem>
{
    public void Configure(EntityTypeBuilder<WagerItem> builder)
    {
        builder.ToTable("WagerItems");
        builder.HasKey(i => i.Id);

        builder.Property(i => i.LineAtTimeOfWager).HasColumnType("decimal(8,2)");
        builder.Property(i => i.PointsAtTimeOfWager).HasColumnType("decimal(6,2)"); // as LineSets.Spread / Total

        // A period with wagers on it cannot be deleted.
        builder.HasOne(i => i.GamePeriod)
            .WithMany()
            .HasForeignKey(i => i.GamePeriodId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
