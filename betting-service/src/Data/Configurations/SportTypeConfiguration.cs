using BettingService.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BettingService.Data.Configurations;

public class SportTypeConfiguration : IEntityTypeConfiguration<SportType>
{
    public void Configure(EntityTypeBuilder<SportType> builder)
    {
        builder.ToTable("SportTypes");
        builder.HasKey(s => s.Id);

        builder.Property(s => s.Name).HasMaxLength(100);
        builder.Property(s => s.Code).HasMaxLength(20);
        // Column defaults to 1; an explicit false is still sent (see LineSetConfiguration).
        builder.Property(s => s.IsActive).HasDefaultValue(true);

        builder.HasIndex(s => s.Code).IsUnique();

        // Created by InitialCreate; database/seed/06_betting_sport_types.sql inserts the same rows by code.
        // Change sports through the API (GameService), not here: editing these rows makes the next
        // migration overwrite them, including names or IsActive that admins have changed since.
        builder.HasData(
            new SportType { Id = 1,  Name = "Football (NFL)",     Code = "NFL",   IsActive = true, DisplayOrder = 1 },
            new SportType { Id = 2,  Name = "Football (NCAAF)",   Code = "NCAAF", IsActive = true, DisplayOrder = 2 },
            new SportType { Id = 3,  Name = "Basketball (NBA)",   Code = "NBA",   IsActive = true, DisplayOrder = 3 },
            new SportType { Id = 4,  Name = "Basketball (NCAAB)", Code = "NCAAB", IsActive = true, DisplayOrder = 4 },
            new SportType { Id = 5,  Name = "Baseball (MLB)",     Code = "MLB",   IsActive = true, DisplayOrder = 5 },
            new SportType { Id = 6,  Name = "Hockey (NHL)",       Code = "NHL",   IsActive = true, DisplayOrder = 6 },
            new SportType { Id = 7,  Name = "Soccer",             Code = "SOC",   IsActive = true, DisplayOrder = 7 },
            new SportType { Id = 8,  Name = "Boxing / MMA",       Code = "FIGHT", IsActive = true, DisplayOrder = 8 },
            new SportType { Id = 9,  Name = "Tennis",             Code = "TEN",   IsActive = true, DisplayOrder = 9 },
            new SportType { Id = 10, Name = "Golf",               Code = "GOLF",  IsActive = true, DisplayOrder = 10 });
    }
}
