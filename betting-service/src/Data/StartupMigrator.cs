using Microsoft.EntityFrameworkCore;

namespace BettingService.Data;

/// <summary>
/// Applies EF migrations at Development startup (the only place the service migrates itself).
/// <list type="bullet">
/// <item>SQL Server unreachable: logged and skipped, so the API can still start without it.</item>
/// <item>Any other failure stops startup: a model change without a migration
/// (<c>PendingModelChangesWarning</c>), a migration guard's <c>THROW</c>, a failing migration.
/// Running against a half-migrated database only moves the failure to the first request.</item>
/// </list>
/// </summary>
public static class StartupMigrator
{
    public static async Task MigrateAsync(BettingDbContext db, IHostEnvironment environment, ILogger logger, CancellationToken ct = default)
    {
        // Checked first, without the database: on a brand-new database EF raises the same error
        // before creating it, and the failure would then look like an unreachable server.
        if (db.Database.HasPendingModelChanges())
            throw new InvalidOperationException(
                "The betting model has changes that no migration creates (PendingModelChangesWarning): " +
                "run 'dotnet ef migrations add <Name>' from betting-service/src.");

        try
        {
            await SeedHistoryForScriptedDatabaseAsync(db, logger, ct);

            // Finding #20, phase 2: clear wagers/shades that still hold betting-service ids.
            await AccountsIdsMigrationGuard.PrepareAsync(db, environment, logger, ct);

            logger.LogInformation("[STARTUP] Applying pending migrations (will create DB if absent)...");
            await db.Database.MigrateAsync(ct);
            logger.LogInformation("[STARTUP] Migrations complete.");
        }
        catch (Exception ex)
        {
            // Ask the database rather than classify the exception: SQL errors from a broken migration
            // and from a missing server are both SqlExceptions.
            if (await db.Database.CanConnectAsync(ct))
                throw;

            logger.LogError(ex, "[STARTUP] Database unreachable: continuing startup without migrating.");
        }
    }

    /// <summary>
    /// If the tables were created by the T-SQL scripts, <c>__EFMigrationsHistory</c> may be empty:
    /// record InitialCreate so EF does not try to recreate them. Skipped on a brand-new database,
    /// where this SQL would fail (login error) before <c>MigrateAsync</c> creates it.
    /// </summary>
    private static async Task SeedHistoryForScriptedDatabaseAsync(BettingDbContext db, ILogger logger, CancellationToken ct)
    {
        logger.LogInformation("[STARTUP] Ensuring migration history is seeded...");
        if (!await db.Database.CanConnectAsync(ct))
            return;

        await db.Database.ExecuteSqlRawAsync("""
            IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.TABLES
                           WHERE TABLE_NAME = '__EFMigrationsHistory')
            BEGIN
                CREATE TABLE [__EFMigrationsHistory] (
                    [MigrationId]    nvarchar(150) NOT NULL,
                    [ProductVersion] nvarchar(32)  NOT NULL,
                    CONSTRAINT [PK___EFMigrationsHistory] PRIMARY KEY ([MigrationId])
                );
            END

            IF NOT EXISTS (SELECT 1 FROM [__EFMigrationsHistory]
                           WHERE [MigrationId] = '20260409120000_InitialCreate')
                AND EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.TABLES
                            WHERE TABLE_NAME = 'AuditLogs')
            BEGIN
                INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
                VALUES ('20260409120000_InitialCreate', '8.0.0');
            END
            """, ct);
    }
}
