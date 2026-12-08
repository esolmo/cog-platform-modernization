-- =============================================================================
-- admin-service: AuditLogs.Username
-- Generated with `dotnet ef migrations script 20260409120000_InitialCreate 20260411000000_AddUsernameToAuditLog --idempotent`.
-- Run order: 002. Idempotent. Run with sqlcmd -b -I.
-- =============================================================================
BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260411000000_AddUsernameToAuditLog'
)
BEGIN
    ALTER TABLE [AuditLogs] ADD [Username] nvarchar(100) NOT NULL DEFAULT N'system';
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260411000000_AddUsernameToAuditLog'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20260411000000_AddUsernameToAuditLog', N'10.0.15');
END;

COMMIT;
GO

