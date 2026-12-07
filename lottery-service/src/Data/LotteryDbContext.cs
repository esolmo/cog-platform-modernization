using LotteryService.Entities;
using Microsoft.EntityFrameworkCore;

namespace LotteryService.Data;

public class LotteryDbContext(DbContextOptions<LotteryDbContext> options) : DbContext(options)
{
    public DbSet<LotteryGame> LotteryGames => Set<LotteryGame>();
    public DbSet<DrawingDetail> DrawingDetails => Set<DrawingDetail>();
    public DbSet<LotteryTicket> LotteryTickets => Set<LotteryTicket>();
    public DbSet<LotteryPickEntry> LotteryPickEntries => Set<LotteryPickEntry>();
    public DbSet<DrawingResultCorrection> DrawingResultCorrections => Set<DrawingResultCorrection>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<LotteryGame>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(100).IsRequired();
            e.Property(x => x.StraightPrizeMultiplier).HasColumnType("decimal(9,2)").HasDefaultValue(LotteryPrizes.DefaultMultiplier);
            e.Property(x => x.BoxedPrizeMultiplier).HasColumnType("decimal(9,2)").HasDefaultValue(LotteryPrizes.DefaultMultiplier);
            e.Property(x => x.PrizesUpdatedBy).HasMaxLength(100);
            e.HasData(
                new LotteryGame { Id = 1, GameType = LotteryGameType.Pick3, Name = "Pick 3" },
                new LotteryGame { Id = 2, GameType = LotteryGameType.Pick4, Name = "Pick 4" }
            );
        });

        modelBuilder.Entity<DrawingDetail>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(100).IsRequired();
            e.Property(x => x.TimeZoneId).HasMaxLength(100);
            // A concurrency token: two results posted at once cannot both be saved.
            e.Property(x => x.WinningNumbers).HasMaxLength(4).IsConcurrencyToken();
            e.Property(x => x.ResultVersion).IsConcurrencyToken();
            e.Property(x => x.ResultPostedBy).HasMaxLength(100);
            e.HasOne(x => x.LotteryGame)
             .WithMany(x => x.Drawings)
             .HasForeignKey(x => x.LotteryGameId)
             .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<LotteryTicket>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Total).HasColumnType("decimal(18,2)");
            e.Property(x => x.Description).HasMaxLength(4000);
            e.Property(x => x.Payout).HasColumnType("decimal(18,2)");
            // Grading reads a drawing's pending tickets.
            e.HasIndex(x => new { x.DrawingDetailId, x.Status });
            e.HasOne(x => x.DrawingDetail)
             .WithMany(x => x.Tickets)
             .HasForeignKey(x => x.DrawingDetailId)
             .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<DrawingResultCorrection>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.PreviousNumbers).HasMaxLength(4).IsRequired();
            e.Property(x => x.NewNumbers).HasMaxLength(4).IsRequired();
            e.Property(x => x.Reason).HasMaxLength(500).IsRequired();
            e.Property(x => x.CorrectedBy).HasMaxLength(100).IsRequired();
            e.HasIndex(x => new { x.DrawingDetailId, x.ResultVersion }).IsUnique();
            e.HasOne(x => x.DrawingDetail)
             .WithMany(x => x.Corrections)
             .HasForeignKey(x => x.DrawingDetailId)
             .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<LotteryPickEntry>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Amount).HasColumnType("decimal(18,2)");
            e.Property(x => x.Cost).HasColumnType("decimal(18,2)");
            e.Property(x => x.Prize).HasColumnType("decimal(18,2)");
            e.HasOne(x => x.Ticket)
             .WithMany(x => x.Picks)
             .HasForeignKey(x => x.TicketId)
             .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
