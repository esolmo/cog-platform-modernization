-- =============================================================================
-- admin-service: Initial Schema
-- Replaces: Admin/ Delphi desktop + LoginsRoles/ Delphi desktop
-- Run order: 001
-- =============================================================================
SET NOCOUNT ON;
GO

-- admin-service's ApplicationUsers, Roles, Permissions, UserRoles and RolePermissions are
-- no longer created: users, roles and permissions live in auth-service (finding #20, phase 4b).
-- Existing databases move theirs to admin_backup with 002_RetireUserAndRoleTables.sql.

-- ─── System Configuration ────────────────────────────────────────────────────

IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_NAME = 'SystemConfigurations')
CREATE TABLE SystemConfigurations (
    Id                INT            NOT NULL IDENTITY PRIMARY KEY,
    [Key]             NVARCHAR(200)  NOT NULL,
    [Value]           NVARCHAR(MAX)  NULL,
    Category          NVARCHAR(100)  NULL,
    Description       NVARCHAR(500)  NULL,
    IsEncrypted       BIT            NOT NULL DEFAULT 0,
    UpdatedAt         DATETIME2      NOT NULL DEFAULT SYSUTCDATETIME(),
    UpdatedByUserId   INT            NULL
);
GO

-- ─── Audit Log ───────────────────────────────────────────────────────────────

IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_NAME = 'AuditLogs')
CREATE TABLE AuditLogs (
    Id              BIGINT         NOT NULL IDENTITY PRIMARY KEY,
    UserId          INT            NULL,
    Username        NVARCHAR(100)  NOT NULL,
    Action          NVARCHAR(100)  NOT NULL,  -- Create, Update, Delete, Login, etc.
    EntityType      NVARCHAR(100)  NULL,
    EntityId        NVARCHAR(100)  NULL,
    OldValues       NVARCHAR(MAX)  NULL,      -- JSON snapshot before change
    NewValues       NVARCHAR(MAX)  NULL,      -- JSON snapshot after change
    IpAddress       NVARCHAR(50)   NULL,
    OccurredAt      DATETIME2      NOT NULL DEFAULT SYSUTCDATETIME()
);
GO

-- ─── Indexes ─────────────────────────────────────────────────────────────────

GO
GO
GO
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_SystemConfigurations_Key')
    CREATE UNIQUE INDEX IX_SystemConfigurations_Key ON SystemConfigurations([Key]);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_AuditLogs_UserId_OccurredAt')
    CREATE INDEX IX_AuditLogs_UserId_OccurredAt ON AuditLogs(UserId, OccurredAt DESC);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_AuditLogs_EntityType_EntityId')
    CREATE INDEX IX_AuditLogs_EntityType_EntityId ON AuditLogs(EntityType, EntityId);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_AuditLogs_OccurredAt')
    CREATE INDEX IX_AuditLogs_OccurredAt ON AuditLogs(OccurredAt DESC);
GO
