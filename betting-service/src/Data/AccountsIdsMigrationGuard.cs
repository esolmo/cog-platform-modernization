using BettingService.Migrations;
using Microsoft.EntityFrameworkCore;

namespace BettingService.Data;

/// <summary>
/// Runs before migrations (review finding #20, phase 2). Wagers and shades written before the
/// <see cref="AccountsServiceIds"/> migration hold betting-service customer/agent ids; after it,
/// the same numbers are read as accounts-service ids and would point at other people.
/// <list type="bullet">
/// <item>Development / Testing: those rows are test data; they are deleted, with a warning.</item>
/// <item>Any other environment: it throws rather than delete. Program.cs only migrates at startup
/// in Development, so this is a safety net for callers that pass another environment.</item>
/// </list>
/// The real protection outside Development is the migration itself: it refuses to run
/// (SQL error 50020) while such rows exist, whatever deploys it. There is no real data today
/// (decision 3); if there ever is, it needs mapping by login name, not deleting.
/// </summary>
public static class AccountsIdsMigrationGuard
{
    public static async Task PrepareAsync(BettingDbContext db, IHostEnvironment environment, ILogger logger, CancellationToken ct = default)
    {
        if (!await db.Database.CanConnectAsync(ct))
            return;   // brand-new database: nothing to protect

        var applied = (await db.Database.GetAppliedMigrationsAsync(ct)).ToList();
        if (applied.Count == 0 || applied.Contains(AccountsServiceIds.Id))
            return;   // empty schema, or already switched

        var wagers = await CountAsync(db, "Wagers", ct);
        var shades = await CountAsync(db, "LineShades", ct);
        if (wagers == 0 && shades == 0)
            return;

        if (!environment.IsDevelopment() && !environment.IsEnvironment("Testing"))
            throw new InvalidOperationException(
                $"Refusing to migrate betting-service to accounts-service ids: {wagers} wager(s) and {shades} shade(s) " +
                "hold betting-service ids. Map them by login name first (finding #20, phase 2).");

        logger.LogWarning(
            "[{Environment}] Deleting {Wagers} wager(s) and {Shades} shade(s) that hold betting-service ids " +
            "before switching to accounts-service ids (finding #20, phase 2)",
            environment.EnvironmentName, wagers, shades);

        await db.Database.ExecuteSqlRawAsync("""
            DELETE FROM [WagerItems];
            UPDATE [Transactions] SET [RelatedWagerId] = NULL WHERE [RelatedWagerId] IS NOT NULL;
            DELETE FROM [Wagers];
            DELETE FROM [LineShades];
            """, ct);
    }

    private static async Task<int> CountAsync(BettingDbContext db, string table, CancellationToken ct) =>
        await db.Database.SqlQueryRaw<int>($"SELECT COUNT(*) AS [Value] FROM [{table}]").SingleAsync(ct);
}
