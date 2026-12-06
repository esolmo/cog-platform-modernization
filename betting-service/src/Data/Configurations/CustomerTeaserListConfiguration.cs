using BettingService.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BettingService.Data.Configurations;

public class CustomerTeaserListConfiguration : IEntityTypeConfiguration<CustomerTeaserList>
{
    public void Configure(EntityTypeBuilder<CustomerTeaserList> builder)
    {
        builder.ToTable("CustomerTeaserLists");
        builder.HasKey(l => l.CustomerId);
        builder.Property(l => l.CustomerId).ValueGeneratedNever();
        builder.Property(l => l.UpdatedBy).HasMaxLength(100).IsRequired();

        builder.HasMany(l => l.Teasers)
            .WithOne(t => t.List)
            .HasForeignKey(t => t.CustomerId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class CustomerTeaserConfiguration : IEntityTypeConfiguration<CustomerTeaser>
{
    public void Configure(EntityTypeBuilder<CustomerTeaser> builder)
    {
        builder.ToTable("CustomerTeasers");
        builder.HasKey(t => new { t.CustomerId, t.TeaserSpecId });

        builder.HasOne(t => t.TeaserSpec)
            .WithMany()
            .HasForeignKey(t => t.TeaserSpecId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
