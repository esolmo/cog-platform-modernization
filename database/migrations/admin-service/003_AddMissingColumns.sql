-- =============================================================================
-- admin-service: ApplicationUsers.UpdatedAt; UserRoles.AssignedAt and AssignedByUserId
-- Generated with `dotnet ef migrations script 20260411000000_AddUsernameToAuditLog 20260411000001_AddMissingColumns --idempotent`.
-- Run order: 003. Idempotent. Run with sqlcmd -b -I.
-- =============================================================================
BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260411000001_AddMissingColumns'
)
BEGIN
    ALTER TABLE [ApplicationUsers] ADD [UpdatedAt] datetime2 NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260411000001_AddMissingColumns'
)
BEGIN
    ALTER TABLE [UserRoles] ADD [AssignedAt] datetime2 NOT NULL DEFAULT (GETUTCDATE());
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260411000001_AddMissingColumns'
)
BEGIN
    ALTER TABLE [UserRoles] ADD [AssignedByUserId] int NOT NULL DEFAULT 0;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260411000001_AddMissingColumns'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20260411000001_AddMissingColumns', N'10.0.15');
END;

COMMIT;
GO

