-- =============================================================================
-- admin-service: drops the admin_backup tables one release later. No undo: take a backup first.
-- Refuses (50034) while the backups hold users and were moved less than 7 days ago;
-- to drop them now on purpose: CREATE TABLE admin_backup.ConfirmEarlyDrop (Id int); then run it again.
-- Generated with `dotnet ef migrations script 20261207090000_RetireUserAndRoleTables 20261208090000_DropAdminBackupTables --idempotent`.
-- Run order: 006. Idempotent. Run with sqlcmd -b -I.
-- =============================================================================
BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261208090000_DropAdminBackupTables'
)
BEGIN
    IF OBJECT_ID(N'[admin_backup].[ConfirmEarlyDrop]', N'U') IS NULL
       AND EXISTS (SELECT 1 FROM sys.tables t
                   JOIN sys.partitions p ON p.object_id = t.object_id AND p.index_id IN (0, 1)
                   WHERE t.schema_id = SCHEMA_ID(N'admin_backup') AND t.name IN (N'ApplicationUsers', N'UserRoles', N'RolePermissions')
                     AND p.rows > 0)
       AND EXISTS (SELECT 1 FROM sys.tables
                   WHERE schema_id = SCHEMA_ID(N'admin_backup') AND name IN (N'UserRoles', N'RolePermissions', N'ApplicationUsers', N'Roles', N'Permissions')
                     AND modify_date > DATEADD(day, -7, GETDATE()))
        THROW 50034, 'The admin_backup tables still hold users and were moved less than 7 days ago: they are kept for one release. Apply DropAdminBackupTables in the next release, or, to drop them now, run CREATE TABLE admin_backup.ConfirmEarlyDrop (Id int) and apply the migrations again.', 1;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261208090000_DropAdminBackupTables'
)
BEGIN
    DECLARE @backups TABLE (object_id int PRIMARY KEY);
    INSERT INTO @backups
    SELECT object_id FROM sys.tables WHERE schema_id = SCHEMA_ID(N'admin_backup') AND name IN (N'UserRoles', N'RolePermissions', N'ApplicationUsers', N'Roles', N'Permissions');

    DECLARE @drop nvarchar(max) = N'';
    SELECT @drop += N'ALTER TABLE ' + QUOTENAME(SCHEMA_NAME(t.schema_id)) + N'.' + QUOTENAME(t.name)
                  + N' DROP CONSTRAINT ' + QUOTENAME(fk.name) + N';'
    FROM sys.foreign_keys fk
    JOIN sys.tables t ON t.object_id = fk.parent_object_id
    WHERE fk.referenced_object_id IN (SELECT object_id FROM @backups)
      AND fk.parent_object_id NOT IN (SELECT object_id FROM @backups);
    EXEC sys.sp_executesql @drop;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261208090000_DropAdminBackupTables'
)
BEGIN
    DROP TABLE IF EXISTS [admin_backup].[UserRoles];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261208090000_DropAdminBackupTables'
)
BEGIN
    DROP TABLE IF EXISTS [admin_backup].[RolePermissions];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261208090000_DropAdminBackupTables'
)
BEGIN
    DROP TABLE IF EXISTS [admin_backup].[ApplicationUsers];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261208090000_DropAdminBackupTables'
)
BEGIN
    DROP TABLE IF EXISTS [admin_backup].[Roles];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261208090000_DropAdminBackupTables'
)
BEGIN
    DROP TABLE IF EXISTS [admin_backup].[Permissions];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261208090000_DropAdminBackupTables'
)
BEGIN
    DROP TABLE IF EXISTS [admin_backup].[ConfirmEarlyDrop];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261208090000_DropAdminBackupTables'
)
BEGIN
    IF SCHEMA_ID(N'admin_backup') IS NOT NULL
       AND NOT EXISTS (SELECT 1 FROM sys.objects WHERE schema_id = SCHEMA_ID(N'admin_backup'))
        DROP SCHEMA [admin_backup];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261208090000_DropAdminBackupTables'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261208090000_DropAdminBackupTables', N'10.0.15');
END;

COMMIT;
GO

