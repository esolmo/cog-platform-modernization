-- =============================================================================
-- auth-service: no schema change (refresh-token revocation became a concurrency token in the
-- EF model only); records the migration
-- Generated with `dotnet ef migrations script 20260410180000_SeedAdminUser 20261205001911_RefreshTokenRevocationConcurrency --idempotent`.
-- Run order: 004. Idempotent. Run with sqlcmd -b -I.
-- =============================================================================
BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261205001911_RefreshTokenRevocationConcurrency'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261205001911_RefreshTokenRevocationConcurrency', N'10.0.15');
END;

COMMIT;
GO

