-- =============================================================================
-- betting-service: initial schema (sport types, games, periods, lines, wagers) and the sport types
-- Replaces: BetMaker/ and LinesManager/ (Delphi) + Cog-web-betting sports pages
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
    CREATE TABLE [AuditLogs] (
        [Id] bigint NOT NULL IDENTITY,
        [EntityType] nvarchar(100) NOT NULL,
        [EntityId] int NOT NULL,
        [Action] nvarchar(100) NOT NULL,
        [OldValues] nvarchar(max) NULL,
        [NewValues] nvarchar(max) NULL,
        [PerformedBy] nvarchar(100) NOT NULL,
        [IpAddress] nvarchar(50) NULL,
        [PerformedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_AuditLogs] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE TABLE [SportTypes] (
        [Id] int NOT NULL IDENTITY,
        [Name] nvarchar(100) NOT NULL,
        [Code] nvarchar(20) NOT NULL,
        [IsActive] bit NOT NULL DEFAULT CAST(1 AS bit),
        [DisplayOrder] int NOT NULL,
        CONSTRAINT [PK_SportTypes] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE TABLE [Agents] (
        [Id] int NOT NULL IDENTITY,
        [LoginName] nvarchar(50) NOT NULL,
        [PasswordHash] nvarchar(256) NOT NULL,
        [Name] nvarchar(200) NOT NULL,
        [Email] nvarchar(200) NULL,
        [ParentAgentId] int NULL,
        [AgentType] int NOT NULL,
        [IsActive] bit NOT NULL DEFAULT CAST(1 AS bit),
        [CreatedAt] datetime2 NOT NULL,
        [UpdatedAt] datetime2 NULL,
        CONSTRAINT [PK_Agents] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_Agents_Agents_ParentAgentId] FOREIGN KEY ([ParentAgentId]) REFERENCES [Agents] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE TABLE [Games] (
        [Id] int NOT NULL IDENTITY,
        [SportTypeId] int NOT NULL,
        [HomeTeam] nvarchar(100) NOT NULL,
        [AwayTeam] nvarchar(100) NOT NULL,
        [GameDate] datetime2 NOT NULL,
        [Status] int NOT NULL,
        [RotationNumber] nvarchar(20) NULL,
        [CreatedAt] datetime2 NOT NULL,
        [UpdatedAt] datetime2 NULL,
        CONSTRAINT [PK_Games] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_Games_SportTypes_SportTypeId] FOREIGN KEY ([SportTypeId]) REFERENCES [SportTypes] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE TABLE [AgentPermissions] (
        [Id] int NOT NULL IDENTITY,
        [AgentId] int NOT NULL,
        [PermissionKey] nvarchar(100) NOT NULL,
        [IsGranted] bit NOT NULL DEFAULT CAST(1 AS bit),
        CONSTRAINT [PK_AgentPermissions] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_AgentPermissions_Agents_AgentId] FOREIGN KEY ([AgentId]) REFERENCES [Agents] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE TABLE [Customers] (
        [Id] int NOT NULL IDENTITY,
        [LoginName] nvarchar(50) NOT NULL,
        [PasswordHash] nvarchar(256) NOT NULL,
        [FirstName] nvarchar(100) NOT NULL,
        [LastName] nvarchar(100) NOT NULL,
        [Email] nvarchar(200) NULL,
        [Phone] nvarchar(50) NULL,
        [AgentId] int NOT NULL,
        [Status] int NOT NULL,
        [IsVip] bit NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        [UpdatedAt] datetime2 NULL,
        [Notes] nvarchar(1000) NULL,
        CONSTRAINT [PK_Customers] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_Customers_Agents_AgentId] FOREIGN KEY ([AgentId]) REFERENCES [Agents] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE TABLE [GamePeriods] (
        [Id] int NOT NULL IDENTITY,
        [GameId] int NOT NULL,
        [PeriodDescription] nvarchar(100) NOT NULL,
        [PeriodNumber] int NOT NULL,
        CONSTRAINT [PK_GamePeriods] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_GamePeriods_Games_GameId] FOREIGN KEY ([GameId]) REFERENCES [Games] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE TABLE [CustomerBalances] (
        [Id] int NOT NULL IDENTITY,
        [CustomerId] int NOT NULL,
        [Balance] decimal(18,2) NOT NULL,
        [CreditLimit] decimal(18,2) NOT NULL,
        [TemporaryCreditLimit] decimal(18,2) NOT NULL,
        [CasinoBalance] decimal(18,2) NOT NULL,
        [FreePlaysBalance] decimal(18,2) NOT NULL,
        [LastUpdated] datetime2 NOT NULL,
        CONSTRAINT [PK_CustomerBalances] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_CustomerBalances_Customers_CustomerId] FOREIGN KEY ([CustomerId]) REFERENCES [Customers] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE TABLE [CustomerLimits] (
        [Id] int NOT NULL IDENTITY,
        [CustomerId] int NOT NULL,
        [MaxWagerStraight] decimal(18,2) NOT NULL,
        [MaxWagerParlay] decimal(18,2) NOT NULL,
        [MaxWagerTeaser] decimal(18,2) NOT NULL,
        [MaxWagerIfBet] decimal(18,2) NOT NULL,
        [MaxWagerReverse] decimal(18,2) NOT NULL,
        [MinWager] decimal(18,2) NOT NULL,
        [MaxWinPerTicket] decimal(18,2) NOT NULL,
        [AllowStraight] bit NOT NULL DEFAULT CAST(1 AS bit),
        [AllowParlay] bit NOT NULL DEFAULT CAST(1 AS bit),
        [AllowTeaser] bit NOT NULL DEFAULT CAST(1 AS bit),
        [AllowIfBet] bit NOT NULL DEFAULT CAST(1 AS bit),
        [AllowReverse] bit NOT NULL DEFAULT CAST(1 AS bit),
        [AllowCasino] bit NOT NULL DEFAULT CAST(1 AS bit),
        [AllowLottery] bit NOT NULL DEFAULT CAST(1 AS bit),
        CONSTRAINT [PK_CustomerLimits] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_CustomerLimits_Customers_CustomerId] FOREIGN KEY ([CustomerId]) REFERENCES [Customers] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE TABLE [Wagers] (
        [Id] int NOT NULL IDENTITY,
        [CustomerId] int NOT NULL,
        [AgentId] int NOT NULL,
        [WagerType] int NOT NULL,
        [Status] int NOT NULL,
        [RiskAmount] decimal(18,2) NOT NULL,
        [WinAmount] decimal(18,2) NOT NULL,
        [ActualPayout] decimal(18,2) NULL,
        [TicketNumber] nvarchar(50) NULL,
        [Notes] nvarchar(500) NULL,
        [CreatedAt] datetime2 NOT NULL,
        [GradedAt] datetime2 NULL,
        [GradedBy] nvarchar(100) NULL,
        [IdempotencyKey] nvarchar(100) NULL,
        CONSTRAINT [PK_Wagers] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_Wagers_Customers_CustomerId] FOREIGN KEY ([CustomerId]) REFERENCES [Customers] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE TABLE [Transactions] (
        [Id] int NOT NULL IDENTITY,
        [CustomerId] int NOT NULL,
        [TransactionType] int NOT NULL,
        [Amount] decimal(18,2) NOT NULL,
        [BalanceBefore] decimal(18,2) NOT NULL,
        [BalanceAfter] decimal(18,2) NOT NULL,
        [Description] nvarchar(500) NULL,
        [RelatedWagerId] int NULL,
        [CreatedBy] nvarchar(100) NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_Transactions] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_Transactions_Customers_CustomerId] FOREIGN KEY ([CustomerId]) REFERENCES [Customers] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_Transactions_Wagers_RelatedWagerId] FOREIGN KEY ([RelatedWagerId]) REFERENCES [Wagers] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE TABLE [LineSets] (
        [Id] int NOT NULL IDENTITY,
        [GamePeriodId] int NOT NULL,
        [Spread] decimal(6,2) NULL,
        [SpreadJuice] decimal(6,2) NULL,
        [HomeMoneyLine] decimal(8,2) NULL,
        [AwayMoneyLine] decimal(8,2) NULL,
        [Total] decimal(6,2) NULL,
        [OverJuice] decimal(6,2) NULL,
        [UnderJuice] decimal(6,2) NULL,
        [OfferingSpread] bit NOT NULL DEFAULT CAST(1 AS bit),
        [OfferingMoneyLine] bit NOT NULL DEFAULT CAST(1 AS bit),
        [OfferingTotal] bit NOT NULL DEFAULT CAST(1 AS bit),
        [LastModified] datetime2 NOT NULL,
        [ModifiedBy] nvarchar(100) NULL,
        CONSTRAINT [PK_LineSets] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_LineSets_GamePeriods_GamePeriodId] FOREIGN KEY ([GamePeriodId]) REFERENCES [GamePeriods] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE TABLE [WagerItems] (
        [Id] int NOT NULL IDENTITY,
        [WagerId] int NOT NULL,
        [GamePeriodId] int NOT NULL,
        [ItemType] int NOT NULL,
        [Side] int NOT NULL,
        [LineAtTimeOfWager] decimal(8,2) NOT NULL,
        [Status] int NOT NULL,
        [HomeScore] int NULL,
        [AwayScore] int NULL,
        CONSTRAINT [PK_WagerItems] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_WagerItems_Wagers_WagerId] FOREIGN KEY ([WagerId]) REFERENCES [Wagers] ([Id]) ON DELETE CASCADE,
        CONSTRAINT [FK_WagerItems_GamePeriods_GamePeriodId] FOREIGN KEY ([GamePeriodId]) REFERENCES [GamePeriods] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE TABLE [LineShades] (
        [Id] int NOT NULL IDENTITY,
        [LineSetId] int NOT NULL,
        [AgentId] int NOT NULL,
        [SpreadAdjustment] decimal(6,2) NULL,
        [HomeMoneyLineAdjustment] decimal(8,2) NULL,
        [AwayMoneyLineAdjustment] decimal(8,2) NULL,
        [TotalAdjustment] decimal(6,2) NULL,
        [CreatedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_LineShades] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_LineShades_LineSets_LineSetId] FOREIGN KEY ([LineSetId]) REFERENCES [LineSets] ([Id]) ON DELETE CASCADE,
        CONSTRAINT [FK_LineShades_Agents_AgentId] FOREIGN KEY ([AgentId]) REFERENCES [Agents] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_AgentPermissions_AgentId] ON [AgentPermissions] ([AgentId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Agents_LoginName] ON [Agents] ([LoginName]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Agents_ParentAgentId] ON [Agents] ([ParentAgentId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_AuditLogs_EntityType_EntityId] ON [AuditLogs] ([EntityType], [EntityId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_AuditLogs_PerformedAt] ON [AuditLogs] ([PerformedAt]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_CustomerBalances_CustomerId] ON [CustomerBalances] ([CustomerId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_CustomerLimits_CustomerId] ON [CustomerLimits] ([CustomerId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Customers_AgentId] ON [Customers] ([AgentId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Customers_LoginName] ON [Customers] ([LoginName]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_GamePeriods_GameId] ON [GamePeriods] ([GameId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Games_GameDate] ON [Games] ([GameDate]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Games_SportTypeId] ON [Games] ([SportTypeId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_LineShades_AgentId] ON [LineShades] ([AgentId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_LineShades_LineSetId] ON [LineShades] ([LineSetId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_LineSets_GamePeriodId] ON [LineSets] ([GamePeriodId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_SportTypes_Code] ON [SportTypes] ([Code]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Transactions_CustomerId] ON [Transactions] ([CustomerId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Transactions_CreatedAt] ON [Transactions] ([CreatedAt]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Transactions_RelatedWagerId] ON [Transactions] ([RelatedWagerId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_WagerItems_GamePeriodId] ON [WagerItems] ([GamePeriodId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_WagerItems_WagerId] ON [WagerItems] ([WagerId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Wagers_CreatedAt] ON [Wagers] ([CreatedAt]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Wagers_CustomerId] ON [Wagers] ([CustomerId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [IX_Wagers_IdempotencyKey] ON [Wagers] ([IdempotencyKey]) WHERE [IdempotencyKey] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    IF EXISTS (SELECT * FROM [sys].[identity_columns] WHERE [name] IN (N'Id', N'Name', N'Code', N'IsActive', N'DisplayOrder') AND [object_id] = OBJECT_ID(N'[SportTypes]'))
        SET IDENTITY_INSERT [SportTypes] ON;
    EXEC(N'INSERT INTO [SportTypes] ([Id], [Name], [Code], [IsActive], [DisplayOrder])
    VALUES (1, N''Football (NFL)'', N''NFL'', CAST(1 AS bit), 1),
    (2, N''Football (NCAAF)'', N''NCAAF'', CAST(1 AS bit), 2),
    (3, N''Basketball (NBA)'', N''NBA'', CAST(1 AS bit), 3),
    (4, N''Basketball (NCAAB)'', N''NCAAB'', CAST(1 AS bit), 4),
    (5, N''Baseball (MLB)'', N''MLB'', CAST(1 AS bit), 5),
    (6, N''Hockey (NHL)'', N''NHL'', CAST(1 AS bit), 6),
    (7, N''Soccer'', N''SOC'', CAST(1 AS bit), 7),
    (8, N''Boxing / MMA'', N''FIGHT'', CAST(1 AS bit), 8),
    (9, N''Tennis'', N''TEN'', CAST(1 AS bit), 9),
    (10, N''Golf'', N''GOLF'', CAST(1 AS bit), 10)');
    IF EXISTS (SELECT * FROM [sys].[identity_columns] WHERE [name] IN (N'Id', N'Name', N'Code', N'IsActive', N'DisplayOrder') AND [object_id] = OBJECT_ID(N'[SportTypes]'))
        SET IDENTITY_INSERT [SportTypes] OFF;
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

