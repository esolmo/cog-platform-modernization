-- =============================================================================
-- admin-service: retire the user and role tables (finding #20, phase 4b step 4)
-- Same change as the EF migration 20261207090000_RetireUserAndRoleTables.
--
-- Users, roles and permissions live in auth-service; admin-service is a facade over it.
-- ApplicationUsers, Roles, Permissions, UserRoles and RolePermissions move, rows, keys and
-- indexes included, to the admin_backup schema and are kept for one release. Foreign keys
-- from tables that stay (FK_SystemConfigurations_User from 001) are dropped first.
--
-- Before running it: the reconciliation script
-- (database/repair/2026-12_auth-user-reconciliation.sql) has been reviewed and applied.
-- Undo within the release: ALTER SCHEMA dbo TRANSFER admin_backup.<table> for each table.
-- Run order: 002. Idempotent.
-- =============================================================================
SET NOCOUNT ON;
SET XACT_ABORT ON;
GO

-- Only databases that still have the tables in dbo need the backup schema (a database
-- created by the current 001 never had them).
IF SCHEMA_ID(N'admin_backup') IS NULL
   AND EXISTS (SELECT 1 FROM sys.tables WHERE schema_id = SCHEMA_ID(N'dbo')
               AND name IN (N'UserRoles', N'RolePermissions', N'ApplicationUsers', N'Roles', N'Permissions'))
    EXEC(N'CREATE SCHEMA [admin_backup]');
GO

BEGIN TRANSACTION;

DECLARE @retired TABLE (object_id int PRIMARY KEY);
INSERT INTO @retired
SELECT object_id FROM sys.tables
WHERE schema_id = SCHEMA_ID(N'dbo')
  AND name IN (N'UserRoles', N'RolePermissions', N'ApplicationUsers', N'Roles', N'Permissions');

DECLARE @sql nvarchar(max) = N'';
SELECT @sql += N'ALTER TABLE ' + QUOTENAME(SCHEMA_NAME(t.schema_id)) + N'.' + QUOTENAME(t.name)
             + N' DROP CONSTRAINT ' + QUOTENAME(fk.name) + N';'
FROM sys.foreign_keys fk
JOIN sys.tables t ON t.object_id = fk.parent_object_id
WHERE fk.referenced_object_id IN (SELECT object_id FROM @retired)
  AND fk.parent_object_id NOT IN (SELECT object_id FROM @retired);
EXEC sys.sp_executesql @sql;

SET @sql = N'';
SELECT @sql += N'ALTER SCHEMA [admin_backup] TRANSFER [dbo].' + QUOTENAME(name) + N';'
FROM sys.tables
WHERE object_id IN (SELECT object_id FROM @retired);
EXEC sys.sp_executesql @sql;

DECLARE @moved int = (SELECT COUNT(*) FROM @retired);
COMMIT;
PRINT CONCAT(@moved, ' admin-service user/role table(s) moved to admin_backup.');
GO
