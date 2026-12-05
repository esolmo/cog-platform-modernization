using BettingService.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BettingService.Data.Configurations;

public class GameConfiguration : IEntityTypeConfiguration<Game>
{
    public void Configure(EntityTypeBuilder<Game> builder)
    {
        builder.ToTable("Games");
        builder.HasKey(g => g.Id);

        builder.Property(g => g.HomeTeam).HasMaxLength(100);
        builder.Property(g => g.AwayTeam).HasMaxLength(100);
        builder.Property(g => g.RotationNumber).HasMaxLength(20);

        builder.HasIndex(g => g.GameDate);

        // A sport type with games cannot be deleted.
        builder.HasOne(g => g.SportType)
            .WithMany(s => s.Games)
            .HasForeignKey(g => g.SportTypeId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasMany(g => g.Periods)
            .WithOne(p => p.Game)
            .HasForeignKey(p => p.GameId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class GamePeriodConfiguration : IEntityTypeConfiguration<GamePeriod>
{
    public void Configure(EntityTypeBuilder<GamePeriod> builder)
    {
        builder.ToTable("GamePeriods");
        builder.HasKey(p => p.Id);

        builder.Property(p => p.PeriodDescription).HasMaxLength(100);
    }
}
