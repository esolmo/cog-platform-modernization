-- =============================================================================
-- admin-service: drop the retired user and role tables (finding #20, phase 4b)
-- Same change as the EF migration 20261208090000_DropAdminBackupTables.
--
-- 002 moved ApplicationUsers, Roles, Permissions, UserRoles and RolePermissions to the
-- admin_backup schema and kept them for one release. This script drops them, and the schema
-- if nothing else is in it. THE ROWS ARE GONE AFTERWARDS: take a database backup first.
--
-- Run it one release after 002, never in the same run: running every script in order on an
-- old database would otherwise move the tables and drop them at once. To make that a
-- decision, the script needs a variable (sqlcmd stops with "variable not defined" without it):
--     sqlcmd -S <server> -U <user> -P <password> -d CogAdmin ^
--            -i 003_DropAdminBackupTables.sql -v ConfirmDrop=YES
--
-- After it, database/repair/2026-12_auth-user-reconciliation.sql can no longer read the old
-- users (AdminSchema=admin_backup): it must have been applied before.
-- Run order: 003. Idempotent: a second run drops nothing.
-- =============================================================================
SET NOCOUNT ON;
SET XACT_ABORT ON;
GO

-- One batch: a refusal ends it before anything is dropped, with or without sqlcmd -b.
IF N'$(ConfirmDrop)' <> N'YES'
    THROW 50033, 'Refusing to drop admin_backup: run with -v ConfirmDrop=YES one release after 002.', 1;

BEGIN TRANSACTION;

DECLARE @backups TABLE (object_id int PRIMARY KEY);
INSERT INTO @backups
SELECT object_id FROM sys.tables
WHERE schema_id = SCHEMA_ID(N'admin_backup')
  AND name IN (N'UserRoles', N'RolePermissions', N'ApplicationUsers', N'Roles', N'Permissions');

-- Keys from any other table into the backups would block the drop.
DECLARE @sql nvarchar(max) = N'';
SELECT @sql += N'ALTER TABLE ' + QUOTENAME(SCHEMA_NAME(t.schema_id)) + N'.' + QUOTENAME(t.name)
             + N' DROP CONSTRAINT ' + QUOTENAME(fk.name) + N';'
FROM sys.foreign_keys fk
JOIN sys.tables t ON t.object_id = fk.parent_object_id
WHERE fk.referenced_object_id IN (SELECT object_id FROM @backups)
  AND fk.parent_object_id NOT IN (SELECT object_id FROM @backups);
EXEC sys.sp_executesql @sql;

-- Children first, so the keys between the backups never block a drop.
DROP TABLE IF EXISTS [admin_backup].[UserRoles];
DROP TABLE IF EXISTS [admin_backup].[RolePermissions];
DROP TABLE IF EXISTS [admin_backup].[ApplicationUsers];
DROP TABLE IF EXISTS [admin_backup].[Roles];
DROP TABLE IF EXISTS [admin_backup].[Permissions];
-- The marker that lets the EF migration drop early (DropAdminBackupTables.EarlyDropMarker).
DROP TABLE IF EXISTS [admin_backup].[ConfirmEarlyDrop];

DECLARE @dropped int = (SELECT COUNT(*) FROM @backups);

IF SCHEMA_ID(N'admin_backup') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.objects WHERE schema_id = SCHEMA_ID(N'admin_backup'))
    EXEC(N'DROP SCHEMA [admin_backup]');

COMMIT;
PRINT CONCAT(@dropped, ' admin_backup table(s) dropped.');
IF SCHEMA_ID(N'admin_backup') IS NOT NULL
    PRINT 'admin_backup still holds other objects and was kept.';
GO
