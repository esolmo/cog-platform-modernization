using BettingService.Entities;
using Microsoft.EntityFrameworkCore;

namespace BettingService.Data;

/// <summary>
/// betting-service's own data: games, lines, wagers and audit. Customers and agents belong to
/// accounts-service and are read through its directory (review finding #20, phase 3).
/// </summary>
public class BettingDbContext(DbContextOptions<BettingDbContext> options) : DbContext(options)
{
    public DbSet<Game> Games => Set<Game>();
    public DbSet<SportType> SportTypes => Set<SportType>();
    public DbSet<GamePeriod> GamePeriods => Set<GamePeriod>();
    public DbSet<LineSet> LineSets => Set<LineSet>();
    public DbSet<LineShade> LineShades => Set<LineShade>();
    public DbSet<Wager> Wagers => Set<Wager>();
    public DbSet<WagerItem> WagerItems => Set<WagerItem>();
    public DbSet<TeaserSpec> TeaserSpecs => Set<TeaserSpec>();
    public DbSet<TeaserSportRule> TeaserSportRules => Set<TeaserSportRule>();
    public DbSet<TeaserPayCardEntry> TeaserPayCards => Set<TeaserPayCardEntry>();
    public DbSet<CustomerTeaserList> CustomerTeaserLists => Set<CustomerTeaserList>();
    public DbSet<CustomerTeaser> CustomerTeasers => Set<CustomerTeaser>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(BettingDbContext).Assembly);
        base.OnModelCreating(modelBuilder);
    }
}
