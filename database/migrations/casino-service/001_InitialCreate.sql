-- =============================================================================
-- casino-service: initial schema (CasinoPlayers, CasinoTransactions)
-- Replaces: Cog-web-betting/crazyhorse/ (Classic ASP Live Dealer pages)
-- Generated with `dotnet ef migrations script 0 20260414000000_InitialCreate --idempotent`:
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
    WHERE [MigrationId] = N'20260414000000_InitialCreate'
)
BEGIN
    CREATE TABLE [CasinoPlayers] (
        [Id] int NOT NULL IDENTITY,
        [CustomerId] nvarchar(50) NOT NULL,
        [Nickname] nvarchar(100) NOT NULL,
        [ExternalPlayerId] nvarchar(100) NOT NULL,
        [CasinoId] int NOT NULL DEFAULT 2,
        [RegisteredAt] datetime2 NOT NULL,
        CONSTRAINT [PK_CasinoPlayers] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260414000000_InitialCreate'
)
BEGIN
    CREATE TABLE [CasinoTransactions] (
        [Id] int NOT NULL IDENTITY,
        [CasinoPlayerId] int NOT NULL,
        [TransactionType] int NOT NULL,
        [Amount] decimal(18,2) NOT NULL,
        [DocumentNumber] int NOT NULL,
        [TransferReference] nvarchar(100) NOT NULL,
        [RemoteReference] nvarchar(100) NOT NULL,
        [Status] int NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        [CompletedAt] datetime2 NULL,
        CONSTRAINT [PK_CasinoTransactions] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_CasinoTransactions_CasinoPlayers_CasinoPlayerId] FOREIGN KEY ([CasinoPlayerId]) REFERENCES [CasinoPlayers] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260414000000_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_CasinoPlayers_CustomerId_CasinoId] ON [CasinoPlayers] ([CustomerId], [CasinoId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260414000000_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_CasinoTransactions_CasinoPlayerId] ON [CasinoTransactions] ([CasinoPlayerId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260414000000_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_CasinoTransactions_DocumentNumber] ON [CasinoTransactions] ([DocumentNumber]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260414000000_InitialCreate'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20260414000000_InitialCreate', N'10.0.15');
END;

COMMIT;
GO

