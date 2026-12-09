using AuthService.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AuthService.Data.Configurations;

public class LoginRecordConfiguration : IEntityTypeConfiguration<LoginRecord>
{
    /// <summary>Long enough for any IPv6 address in text, with a zone.</summary>
    public const int MaxIpLength = 64;

    public void Configure(EntityTypeBuilder<LoginRecord> builder)
    {
        builder.ToTable("LoginRecords");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.IpAddress).HasMaxLength(MaxIpLength).IsRequired();
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(r => r.UserId).OnDelete(DeleteBehavior.Cascade);
        // The IP Checker reads a set of players' sign-ins since a date.
        builder.HasIndex(r => new { r.UserType, r.DomainEntityId, r.LoggedInAt }).IncludeProperties(r => r.IpAddress);
    }
}
