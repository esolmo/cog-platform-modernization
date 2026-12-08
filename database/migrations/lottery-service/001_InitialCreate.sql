-- =============================================================================
-- lottery-service: initial schema (LotteryGames, DrawingDetails, LotteryTickets, LotteryPickEntries)
-- and the Pick 3 / Pick 4 games
-- Replaces: Lottery/ (ASP.NET)
-- Generated with `dotnet ef migrations script 0 20260716181336_InitialCreate --idempotent`:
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
    WHERE [MigrationId] = N'20260716181336_InitialCreate'
)
BEGIN
    CREATE TABLE [LotteryGames] (
        [Id] int NOT NULL IDENTITY,
        [GameType] int NOT NULL,
        [Name] nvarchar(100) NOT NULL,
        [IsActive] bit NOT NULL,
        CONSTRAINT [PK_LotteryGames] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260716181336_InitialCreate'
)
BEGIN
    CREATE TABLE [DrawingDetails] (
        [Id] bigint NOT NULL IDENTITY,
        [LotteryGameId] int NOT NULL,
        [Name] nvarchar(100) NOT NULL,
        [DrawingDate] datetime2 NOT NULL,
        [TimeZoneId] nvarchar(100) NOT NULL,
        [MinutesToDraw] int NOT NULL,
        [IsActive] bit NOT NULL,
        CONSTRAINT [PK_DrawingDetails] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_DrawingDetails_LotteryGames_LotteryGameId] FOREIGN KEY ([LotteryGameId]) REFERENCES [LotteryGames] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260716181336_InitialCreate'
)
BEGIN
    CREATE TABLE [LotteryTickets] (
        [Id] bigint NOT NULL IDENTITY,
        [DrawingDetailId] bigint NOT NULL,
        [CustomerId] int NOT NULL,
        [AgentId] int NOT NULL,
        [DateToPlay] datetime2 NOT NULL,
        [EventDate] datetime2 NOT NULL,
        [Total] decimal(18,2) NOT NULL,
        [Description] nvarchar(500) NOT NULL,
        [PurchasedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_LotteryTickets] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_LotteryTickets_DrawingDetails_DrawingDetailId] FOREIGN KEY ([DrawingDetailId]) REFERENCES [DrawingDetails] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260716181336_InitialCreate'
)
BEGIN
    CREATE TABLE [LotteryPickEntries] (
        [Id] bigint NOT NULL IDENTITY,
        [TicketId] bigint NOT NULL,
        [Number1] int NOT NULL,
        [Number2] int NOT NULL,
        [Number3] int NOT NULL,
        [Number4] int NOT NULL,
        [PickType] int NOT NULL,
        [LotteryGameType] int NOT NULL,
        [PlayCount] int NOT NULL,
        [Amount] decimal(18,2) NOT NULL,
        [Cost] decimal(18,2) NOT NULL,
        [Prize] decimal(18,2) NOT NULL,
        CONSTRAINT [PK_LotteryPickEntries] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_LotteryPickEntries_LotteryTickets_TicketId] FOREIGN KEY ([TicketId]) REFERENCES [LotteryTickets] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260716181336_InitialCreate'
)
BEGIN
    IF EXISTS (SELECT * FROM [sys].[identity_columns] WHERE [name] IN (N'Id', N'GameType', N'IsActive', N'Name') AND [object_id] = OBJECT_ID(N'[LotteryGames]'))
        SET IDENTITY_INSERT [LotteryGames] ON;
    EXEC(N'INSERT INTO [LotteryGames] ([Id], [GameType], [IsActive], [Name])
    VALUES (1, 1, CAST(1 AS bit), N''Pick 3''),
    (2, 2, CAST(1 AS bit), N''Pick 4'')');
    IF EXISTS (SELECT * FROM [sys].[identity_columns] WHERE [name] IN (N'Id', N'GameType', N'IsActive', N'Name') AND [object_id] = OBJECT_ID(N'[LotteryGames]'))
        SET IDENTITY_INSERT [LotteryGames] OFF;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260716181336_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_DrawingDetails_LotteryGameId] ON [DrawingDetails] ([LotteryGameId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260716181336_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_LotteryPickEntries_TicketId] ON [LotteryPickEntries] ([TicketId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260716181336_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_LotteryTickets_DrawingDetailId] ON [LotteryTickets] ([DrawingDetailId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260716181336_InitialCreate'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20260716181336_InitialCreate', N'10.0.15');
END;

COMMIT;
GO

