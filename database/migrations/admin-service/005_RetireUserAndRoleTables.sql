-- =============================================================================
-- admin-service: moves the user and role tables, with their rows, to the admin_backup schema
-- (finding #20, phase 4b). Run database/repair/2026-12_auth-user-reconciliation.sql first.
-- Generated with `dotnet ef migrations script 20261206100000_AuditLogUsesAuthIds 20261207090000_RetireUserAndRoleTables --idempotent`.
-- Run order: 005. Idempotent. Run with sqlcmd -b -I.
-- =============================================================================
BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261207090000_RetireUserAndRoleTables'
)
BEGIN
    IF SCHEMA_ID(N'admin_backup') IS NULL EXEC(N'CREATE SCHEMA [admin_backup];');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261207090000_RetireUserAndRoleTables'
)
BEGIN
    DECLARE @retired TABLE (object_id int PRIMARY KEY);
    INSERT INTO @retired
    SELECT object_id FROM sys.tables WHERE schema_id = SCHEMA_ID(N'dbo') AND name IN (N'UserRoles', N'RolePermissions', N'ApplicationUsers', N'Roles', N'Permissions');

    DECLARE @drop nvarchar(max) = N'';
    SELECT @drop += N'ALTER TABLE ' + QUOTENAME(SCHEMA_NAME(t.schema_id)) + N'.' + QUOTENAME(t.name)
                  + N' DROP CONSTRAINT ' + QUOTENAME(fk.name) + N';'
    FROM sys.foreign_keys fk
    JOIN sys.tables t ON t.object_id = fk.parent_object_id
    WHERE fk.referenced_object_id IN (SELECT object_id FROM @retired)
      AND fk.parent_object_id NOT IN (SELECT object_id FROM @retired);
    EXEC sys.sp_executesql @drop;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261207090000_RetireUserAndRoleTables'
)
BEGIN
    IF OBJECT_ID(N'[dbo].[UserRoles]') IS NOT NULL
        ALTER SCHEMA [admin_backup] TRANSFER [dbo].[UserRoles];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261207090000_RetireUserAndRoleTables'
)
BEGIN
    IF OBJECT_ID(N'[dbo].[RolePermissions]') IS NOT NULL
        ALTER SCHEMA [admin_backup] TRANSFER [dbo].[RolePermissions];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261207090000_RetireUserAndRoleTables'
)
BEGIN
    IF OBJECT_ID(N'[dbo].[ApplicationUsers]') IS NOT NULL
        ALTER SCHEMA [admin_backup] TRANSFER [dbo].[ApplicationUsers];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261207090000_RetireUserAndRoleTables'
)
BEGIN
    IF OBJECT_ID(N'[dbo].[Roles]') IS NOT NULL
        ALTER SCHEMA [admin_backup] TRANSFER [dbo].[Roles];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261207090000_RetireUserAndRoleTables'
)
BEGIN
    IF OBJECT_ID(N'[dbo].[Permissions]') IS NOT NULL
        ALTER SCHEMA [admin_backup] TRANSFER [dbo].[Permissions];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261207090000_RetireUserAndRoleTables'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261207090000_RetireUserAndRoleTables', N'10.0.15');
END;

COMMIT;
GO

