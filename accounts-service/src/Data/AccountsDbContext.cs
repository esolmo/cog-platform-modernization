using AccountsService.Entities;
using Microsoft.EntityFrameworkCore;

namespace AccountsService.Data;

public class AccountsDbContext(DbContextOptions<AccountsDbContext> options) : DbContext(options)
{
    public DbSet<Customer>              Customers              => Set<Customer>();
    public DbSet<Agent>                 Agents                 => Set<Agent>();
    public DbSet<CustomerBalance>       CustomerBalances       => Set<CustomerBalance>();
    public DbSet<CustomerLimits>        CustomerLimits         => Set<CustomerLimits>();
    public DbSet<CustomerTransaction>   CustomerTransactions   => Set<CustomerTransaction>();
    public DbSet<AgentDistribution>     AgentDistributions     => Set<AgentDistribution>();
    public DbSet<CustomerPermissions>   CustomerPermissions    => Set<CustomerPermissions>();
    public DbSet<CustomerComment>       CustomerComments       => Set<CustomerComment>();
    public DbSet<CustomerFreePlay>      CustomerFreePlays      => Set<CustomerFreePlay>();

    public DbSet<LedgerOperation>       LedgerOperations       => Set<LedgerOperation>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AccountsDbContext).Assembly);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        StampBalanceVersions();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        StampBalanceVersions();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    /// <summary>
    /// Every write to a balance row gets a new <see cref="CustomerBalance.Version"/>. EF puts the
    /// original version in the UPDATE's WHERE clause, so whichever of two concurrent writers
    /// commits second fails with <see cref="DbUpdateConcurrencyException"/> instead of silently
    /// overwriting the first (callers that move money retry on that exception).
    /// </summary>
    private void StampBalanceVersions()
    {
        foreach (var entry in ChangeTracker.Entries<CustomerBalance>())
        {
            if (entry.State == EntityState.Modified)
                entry.Entity.Version = Guid.NewGuid();
        }
    }
}
