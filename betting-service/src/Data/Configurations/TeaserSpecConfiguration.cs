using BettingService.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BettingService.Data.Configurations;

public class TeaserSpecConfiguration : IEntityTypeConfiguration<TeaserSpec>
{
    public void Configure(EntityTypeBuilder<TeaserSpec> builder)
    {
        builder.ToTable("TeaserSpecs");
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Name).HasMaxLength(50).IsRequired();
        builder.Property(t => t.Description).HasMaxLength(255);
        builder.HasIndex(t => t.Name).IsUnique();
        builder.Property(t => t.IsBaseOffering).HasDefaultValue(true);

        builder.HasMany(t => t.SportRules)
            .WithOne(r => r.TeaserSpec)
            .HasForeignKey(r => r.TeaserSpecId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasMany(t => t.PayCard)
            .WithOne(p => p.TeaserSpec)
            .HasForeignKey(p => p.TeaserSpecId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class TeaserSportRuleConfiguration : IEntityTypeConfiguration<TeaserSportRule>
{
    public void Configure(EntityTypeBuilder<TeaserSportRule> builder)
    {
        builder.ToTable("TeaserSportRules");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Points).HasColumnType("decimal(5,1)");
        builder.HasIndex(r => new { r.TeaserSpecId, r.SportTypeId, r.ItemType }).IsUnique();

        builder.HasOne(r => r.SportType)
            .WithMany()
            .HasForeignKey(r => r.SportTypeId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class TeaserPayCardEntryConfiguration : IEntityTypeConfiguration<TeaserPayCardEntry>
{
    public void Configure(EntityTypeBuilder<TeaserPayCardEntry> builder)
    {
        builder.ToTable("TeaserPayCards");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Price).HasColumnType("decimal(8,2)");
        builder.HasIndex(p => new { p.TeaserSpecId, p.LegsPicked, p.LegsWon }).IsUnique();
    }
}
