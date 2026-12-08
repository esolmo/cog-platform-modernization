-- =============================================================================
-- auth-service: SeedAdminUser, now empty. It used to insert the `admin` login with
-- the published password Admin123!; only Development start-up creates that login now,
-- and auth-service deactivates it at start-up elsewhere if it still has that password.
-- Generated with `dotnet ef migrations script 20260410165228_SyncModel 20260410180000_SeedAdminUser --idempotent`.
-- Run order: 003. Idempotent. Run with sqlcmd -b -I.
-- =============================================================================
BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260410180000_SeedAdminUser'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20260410180000_SeedAdminUser', N'10.0.15');
END;

COMMIT;
GO

