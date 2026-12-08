-- =============================================================================
-- alerts-service: initial schema (AlertTickets, AlertAttributes, AlertDetails,
-- AlertDetailAttributes, AgentVipSettings, AgentVipCustomers)
-- Replaces: InstantAction/ac/app.js (Node.js Socket.IO) + COGLib/ActionAlert/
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
    CREATE TABLE [AgentVipSettings] (
        [Id] int NOT NULL IDENTITY,
        [AgentId] int NOT NULL,
        [NotificationEmail] nvarchar(200) NOT NULL,
        [UpdatedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_AgentVipSettings] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE TABLE [AlertTickets] (
        [Id] int NOT NULL IDENTITY,
        [WagerNumber] int NOT NULL,
        [AgentId] int NOT NULL,
        [CustomerId] int NOT NULL,
        [CustomerLoginName] nvarchar(20) NOT NULL,
        [InetWagerNumber] nvarchar(50) NOT NULL,
        [WagerType] int NOT NULL,
        [AlertType] int NOT NULL,
        [Amount] decimal(18,2) NOT NULL,
        [Description] nvarchar(500) NOT NULL,
        [IsVipAlert] bit NOT NULL,
        [VipAgentId] int NOT NULL,
        [IsSharpAction] bit NOT NULL,
        [IsSquareAction] bit NOT NULL,
        [InsertedAt] datetime2 NOT NULL,
        [ExpiresAt] datetime2 NOT NULL,
        CONSTRAINT [PK_AlertTickets] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE TABLE [AgentVipCustomers] (
        [Id] int NOT NULL IDENTITY,
        [AgentVipSettingsId] int NOT NULL,
        [CustomerId] int NOT NULL,
        [CustomerLoginName] nvarchar(20) NOT NULL,
        CONSTRAINT [PK_AgentVipCustomers] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_AgentVipCustomers_AgentVipSettings_AgentVipSettingsId] FOREIGN KEY ([AgentVipSettingsId]) REFERENCES [AgentVipSettings] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE TABLE [AlertAttributes] (
        [Id] int NOT NULL IDENTITY,
        [AlertTicketId] int NOT NULL,
        [Name] nvarchar(100) NOT NULL,
        [Value] nvarchar(500) NOT NULL,
        CONSTRAINT [PK_AlertAttributes] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_AlertAttributes_AlertTickets_AlertTicketId] FOREIGN KEY ([AlertTicketId]) REFERENCES [AlertTickets] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE TABLE [AlertDetails] (
        [Id] int NOT NULL IDENTITY,
        [AlertTicketId] int NOT NULL,
        [Description] nvarchar(500) NOT NULL,
        [SportKey] nvarchar(50) NOT NULL,
        CONSTRAINT [PK_AlertDetails] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_AlertDetails_AlertTickets_AlertTicketId] FOREIGN KEY ([AlertTicketId]) REFERENCES [AlertTickets] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE TABLE [AlertDetailAttributes] (
        [Id] int NOT NULL IDENTITY,
        [AlertDetailId] int NOT NULL,
        [Name] nvarchar(100) NOT NULL,
        [Value] nvarchar(500) NOT NULL,
        CONSTRAINT [PK_AlertDetailAttributes] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_AlertDetailAttributes_AlertDetails_AlertDetailId] FOREIGN KEY ([AlertDetailId]) REFERENCES [AlertDetails] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_AgentVipCustomers_AgentVipSettingsId] ON [AgentVipCustomers] ([AgentVipSettingsId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_AgentVipSettings_AgentId] ON [AgentVipSettings] ([AgentId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_AlertAttributes_AlertTicketId] ON [AlertAttributes] ([AlertTicketId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_AlertDetailAttributes_AlertDetailId] ON [AlertDetailAttributes] ([AlertDetailId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_AlertDetails_AlertTicketId] ON [AlertDetails] ([AlertTicketId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_AlertTickets_AgentId] ON [AlertTickets] ([AgentId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_AlertTickets_ExpiresAt] ON [AlertTickets] ([ExpiresAt]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_AlertTickets_InsertedAt] ON [AlertTickets] ([InsertedAt]);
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

