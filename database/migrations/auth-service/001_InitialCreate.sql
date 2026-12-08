-- =============================================================================
-- auth-service: initial schema (Users, Roles, Permissions, RolePermissions, UserRoles, RefreshTokens)
-- and the system roles and permissions
-- Replaces: LoginsRoles/ (Delphi) and the COGDB login tables
-- Generated with `dotnet ef migrations script 0 20260409120000_InitialCreate --idempotent`:
-- the same change as the EF migration, and it records itself in __EFMigrationsHistory,
-- so the service's own migrations treat it as applied.
-- Run order: 001. Idempotent. Run with sqlcmd -b -I (QUOTED_IDENTIFIER on).
-- =============================================================================
IF OBJECT_ID(N'[__EFMigrationsHistory]') IS NULL
BEGIN
    CREATE TABLE [__EFMigrationsHistory] (
        [MigrationId] nvarchar(150) NOT NULL,
        [ProductVersion] nvarchar(32) NOT NULL,
        CONSTRAINT [PK___EFMigrationsHistory] PRIMARY KEY ([MigrationId])
    );
END;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE TABLE [Permissions] (
        [Id] int NOT NULL IDENTITY,
        [Name] nvarchar(100) NOT NULL,
        [Category] nvarchar(50) NOT NULL,
        [Description] nvarchar(500) NULL,
        CONSTRAINT [PK_Permissions] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE TABLE [Roles] (
        [Id] int NOT NULL IDENTITY,
        [Name] nvarchar(50) NOT NULL,
        [Description] nvarchar(500) NULL,
        [IsActive] bit NOT NULL DEFAULT CAST(1 AS bit),
        [CreatedAt] datetime2 NOT NULL,
        [CreatedBy] nvarchar(100) NULL,
        CONSTRAINT [PK_Roles] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE TABLE [Users] (
        [Id] int NOT NULL IDENTITY,
        [LoginName] nvarchar(100) NOT NULL,
        [PasswordHash] nvarchar(256) NOT NULL,
        [UserType] int NOT NULL,
        [IsActive] bit NOT NULL DEFAULT CAST(1 AS bit),
        [Email] nvarchar(200) NULL,
        [MaxLevel] nvarchar(50) NULL,
        [DomainEntityId] int NULL,
        [CreatedAt] datetime2 NOT NULL,
        [LastLoginAt] datetime2 NULL,
        [CreatedBy] nvarchar(100) NULL,
        CONSTRAINT [PK_Users] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE TABLE [RolePermissions] (
        [RoleId] int NOT NULL,
        [PermissionId] int NOT NULL,
        CONSTRAINT [PK_RolePermissions] PRIMARY KEY ([RoleId], [PermissionId]),
        CONSTRAINT [FK_RolePermissions_Permissions_PermissionId] FOREIGN KEY ([PermissionId]) REFERENCES [Permissions] ([Id]) ON DELETE CASCADE,
        CONSTRAINT [FK_RolePermissions_Roles_RoleId] FOREIGN KEY ([RoleId]) REFERENCES [Roles] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE TABLE [RefreshTokens] (
        [Id] int NOT NULL IDENTITY,
        [UserId] int NOT NULL,
        [TokenHash] nvarchar(256) NOT NULL,
        [ExpiresAt] datetime2 NOT NULL,
        [IsRevoked] bit NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        [RevokedReason] nvarchar(200) NULL,
        [CreatedByIp] nvarchar(50) NULL,
        [ReplacedByTokenHash] nvarchar(256) NULL,
        CONSTRAINT [PK_RefreshTokens] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_RefreshTokens_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE TABLE [UserRoles] (
        [UserId] int NOT NULL,
        [RoleId] int NOT NULL,
        [AssignedAt] datetime2 NOT NULL,
        [AssignedBy] nvarchar(100) NULL,
        CONSTRAINT [PK_UserRoles] PRIMARY KEY ([UserId], [RoleId]),
        CONSTRAINT [FK_UserRoles_Roles_RoleId] FOREIGN KEY ([RoleId]) REFERENCES [Roles] ([Id]) ON DELETE CASCADE,
        CONSTRAINT [FK_UserRoles_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Permissions_Name] ON [Permissions] ([Name]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_RefreshTokens_TokenHash] ON [RefreshTokens] ([TokenHash]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_RefreshTokens_UserId_IsRevoked] ON [RefreshTokens] ([UserId], [IsRevoked]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_RolePermissions_PermissionId] ON [RolePermissions] ([PermissionId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Roles_Name] ON [Roles] ([Name]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_UserRoles_RoleId] ON [UserRoles] ([RoleId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Users_LoginName] ON [Users] ([LoginName]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    IF EXISTS (SELECT * FROM [sys].[identity_columns] WHERE [name] IN (N'Id', N'Name', N'Category', N'Description') AND [object_id] = OBJECT_ID(N'[Permissions]'))
        SET IDENTITY_INSERT [Permissions] ON;
    EXEC(N'INSERT INTO [Permissions] ([Id], [Name], [Category], [Description])
    VALUES (1, N''Wagers.Create'', N''Wagers'', N''Create new wagers''),
    (2, N''Wagers.Read'', N''Wagers'', N''View wagers''),
    (3, N''Wagers.Cancel'', N''Wagers'', N''Cancel pending wagers''),
    (4, N''Wagers.Grade'', N''Wagers'', N''Grade/settle wagers''),
    (5, N''Lines.Read'', N''Lines'', N''View betting lines''),
    (6, N''Lines.Write'', N''Lines'', N''Set spreads, moneylines, totals''),
    (7, N''Lines.Shade'', N''Lines'', N''Apply/remove per-agent shades''),
    (8, N''Accounts.Read'', N''Accounts'', N''View customer account details''),
    (9, N''Accounts.Write'', N''Accounts'', N''Edit customer account settings''),
    (10, N''Accounts.Deposit'', N''Accounts'', N''Post deposit transactions''),
    (11, N''Accounts.Withdraw'', N''Accounts'', N''Post withdrawal transactions''),
    (12, N''Agents.Read'', N''Agents'', N''View agent hierarchy''),
    (13, N''Agents.Manage'', N''Agents'', N''Create and manage agents''),
    (14, N''Reports.View'', N''Reports'', N''View operational reports''),
    (15, N''Reports.Export'', N''Reports'', N''Export report data''),
    (16, N''Users.Manage'', N''Admin'', N''Create and manage user accounts''),
    (17, N''Roles.Manage'', N''Admin'', N''Assign and revoke roles''),
    (18, N''System.Config'', N''Admin'', N''Change system configuration''),
    (19, N''Lottery.Manage'', N''Lottery'', N''Manage lottery draws and results''),
    (20, N''Lottery.Play'', N''Lottery'', N''Purchase lottery tickets'')');
    IF EXISTS (SELECT * FROM [sys].[identity_columns] WHERE [name] IN (N'Id', N'Name', N'Category', N'Description') AND [object_id] = OBJECT_ID(N'[Permissions]'))
        SET IDENTITY_INSERT [Permissions] OFF;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    IF EXISTS (SELECT * FROM [sys].[identity_columns] WHERE [name] IN (N'Id', N'Name', N'Description', N'IsActive', N'CreatedAt', N'CreatedBy') AND [object_id] = OBJECT_ID(N'[Roles]'))
        SET IDENTITY_INSERT [Roles] ON;
    EXEC(N'INSERT INTO [Roles] ([Id], [Name], [Description], [IsActive], [CreatedAt], [CreatedBy])
    VALUES (1, N''MasterAgent'', N''Top-level agent with full access'', CAST(1 AS bit), ''2024-01-01T00:00:00.0000000Z'', N''seed''),
    (2, N''Agent'', N''Standard agent — manages customers and wagers'', CAST(1 AS bit), ''2024-01-01T00:00:00.0000000Z'', N''seed''),
    (3, N''SubAgent'', N''Sub-agent under a parent agent'', CAST(1 AS bit), ''2024-01-01T00:00:00.0000000Z'', N''seed''),
    (4, N''LinesManager'', N''Can read and modify betting lines and shades'', CAST(1 AS bit), ''2024-01-01T00:00:00.0000000Z'', N''seed''),
    (5, N''Admin'', N''System administrator — full access to all functions'', CAST(1 AS bit), ''2024-01-01T00:00:00.0000000Z'', N''seed''),
    (6, N''CustomerWeb'', N''Customer accessing the web betting frontend'', CAST(1 AS bit), ''2024-01-01T00:00:00.0000000Z'', N''seed''),
    (7, N''ReportsViewer'', N''Read-only access to reports'', CAST(1 AS bit), ''2024-01-01T00:00:00.0000000Z'', N''seed''),
    (8, N''LotteryManager'', N''Lottery game management'', CAST(1 AS bit), ''2024-01-01T00:00:00.0000000Z'', N''seed'')');
    IF EXISTS (SELECT * FROM [sys].[identity_columns] WHERE [name] IN (N'Id', N'Name', N'Description', N'IsActive', N'CreatedAt', N'CreatedBy') AND [object_id] = OBJECT_ID(N'[Roles]'))
        SET IDENTITY_INSERT [Roles] OFF;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    IF EXISTS (SELECT * FROM [sys].[identity_columns] WHERE [name] IN (N'RoleId', N'PermissionId') AND [object_id] = OBJECT_ID(N'[RolePermissions]'))
        SET IDENTITY_INSERT [RolePermissions] ON;
    EXEC(N'INSERT INTO [RolePermissions] ([RoleId], [PermissionId])
    VALUES (1, 1),
    (1, 2),
    (1, 3),
    (1, 4),
    (1, 5),
    (1, 6),
    (1, 7),
    (1, 8),
    (1, 9),
    (1, 10),
    (1, 11),
    (1, 12),
    (1, 13),
    (1, 14),
    (1, 15),
    (2, 1),
    (2, 2),
    (2, 3),
    (2, 5),
    (2, 8),
    (2, 9),
    (2, 10),
    (2, 11),
    (2, 12),
    (2, 14),
    (3, 1),
    (3, 2),
    (3, 5),
    (3, 8),
    (4, 5),
    (4, 6),
    (4, 7),
    (4, 14),
    (4, 15),
    (5, 1),
    (5, 2),
    (5, 3),
    (5, 4),
    (5, 5),
    (5, 6),
    (5, 7),
    (5, 8);
    INSERT INTO [RolePermissions] ([RoleId], [PermissionId])
    VALUES (5, 9),
    (5, 10),
    (5, 11),
    (5, 12),
    (5, 13),
    (5, 14),
    (5, 15),
    (5, 16),
    (5, 17),
    (5, 18),
    (6, 1),
    (6, 2),
    (6, 5),
    (6, 20),
    (7, 14),
    (7, 15),
    (8, 19)');
    IF EXISTS (SELECT * FROM [sys].[identity_columns] WHERE [name] IN (N'RoleId', N'PermissionId') AND [object_id] = OBJECT_ID(N'[RolePermissions]'))
        SET IDENTITY_INSERT [RolePermissions] OFF;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20260409120000_InitialCreate', N'10.0.15');
END;

COMMIT;
GO

