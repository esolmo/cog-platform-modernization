using AccountsService.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AccountsService.Data.Configurations;

public class LedgerOperationConfiguration : IEntityTypeConfiguration<LedgerOperation>
{
    public void Configure(EntityTypeBuilder<LedgerOperation> builder)
    {
        builder.ToTable("LedgerOperation");
        builder.HasKey(o => o.Id);

        builder.Property(o => o.Reference).HasMaxLength(100).IsRequired();
        builder.HasIndex(o => o.Reference).IsUnique();   // idempotency key

        builder.Property(o => o.Amount).HasPrecision(18, 2);
        builder.Property(o => o.SettledNetAmount).HasPrecision(18, 2);
        builder.Property(o => o.Source).HasMaxLength(50).IsRequired();
        builder.Property(o => o.Description).HasMaxLength(500);
        builder.Property(o => o.CreatedBy).HasMaxLength(100).IsRequired();
        builder.Property(o => o.Kind).HasConversion<int>();
        builder.Property(o => o.Status).HasConversion<int>();

        builder.HasIndex(o => new { o.CustomerId, o.Status });

        builder.HasOne(o => o.Customer)
            .WithMany()
            .HasForeignKey(o => o.CustomerId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
