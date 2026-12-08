-- =============================================================================
-- admin-service: AuditLogs.UserId holds auth-service ids: drops its foreign key to ApplicationUsers
-- Generated with `dotnet ef migrations script 20260411000001_AddMissingColumns 20261206100000_AuditLogUsesAuthIds --idempotent`.
-- Run order: 004. Idempotent. Run with sqlcmd -b -I.
-- =============================================================================
BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261206100000_AuditLogUsesAuthIds'
)
BEGIN
    ALTER TABLE [AuditLogs] DROP CONSTRAINT [FK_AuditLogs_ApplicationUsers_UserId];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261206100000_AuditLogUsesAuthIds'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261206100000_AuditLogUsesAuthIds', N'10.0.15');
END;

COMMIT;
GO

