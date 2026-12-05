using BettingService.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BettingService.Data.Configurations;

public class LineShadeConfiguration : IEntityTypeConfiguration<LineShade>
{
    public void Configure(EntityTypeBuilder<LineShade> builder)
    {
        builder.ToTable("LineShades");
        builder.HasKey(s => s.Id);

        builder.Property(s => s.SpreadAdjustment).HasColumnType("decimal(6,2)");
        builder.Property(s => s.TotalAdjustment).HasColumnType("decimal(6,2)");
        builder.Property(s => s.HomeMoneyLineAdjustment).HasColumnType("decimal(8,2)");
        builder.Property(s => s.AwayMoneyLineAdjustment).HasColumnType("decimal(8,2)");

        // AgentId is an accounts-service id: indexed, no foreign key (finding #20).
        builder.HasIndex(s => s.AgentId);
    }
}
