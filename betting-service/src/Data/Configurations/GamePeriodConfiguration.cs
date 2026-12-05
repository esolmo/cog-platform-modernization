using BettingService.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BettingService.Data.Configurations;

public class GamePeriodConfiguration : IEntityTypeConfiguration<GamePeriod>
{
    public void Configure(EntityTypeBuilder<GamePeriod> builder)
    {
        builder.ToTable("GamePeriods");
        builder.HasKey(p => p.Id);

        builder.Property(p => p.PeriodDescription).HasMaxLength(100);
    }
}
