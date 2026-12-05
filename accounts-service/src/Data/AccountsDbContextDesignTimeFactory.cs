using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace AccountsService.Data;

/// <summary>
/// Used only by <c>dotnet ef</c> (migrations add / script). Builds the context without running
/// Program.cs, so design-time tooling needs no JWT key, HTTP clients or other runtime services.
/// </summary>
public sealed class AccountsDbContextDesignTimeFactory : IDesignTimeDbContextFactory<AccountsDbContext>
{
    public AccountsDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ACCOUNTS_DESIGN_CONNECTION")
            ?? "Server=localhost,1433;Database=CogAccounts;User ID=sa;Password=design-time-only;TrustServerCertificate=True";

        var options = new DbContextOptionsBuilder<AccountsDbContext>()
            .UseSqlServer(connectionString)
            .Options;
        return new AccountsDbContext(options);
    }
}
