-- =============================================================================
-- accounts-service: initial schema (Agent, Customer, CustomerBalance, CustomerLimits, CustomerTransaction)
-- Replaces: Accounts/ Delphi desktop + Cog-web-betting/Accounts/ ASP pages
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
    CREATE TABLE [Agent] (
        [idAgent] int NOT NULL IDENTITY,
        [LoginName] nvarchar(10) NOT NULL,
        [Name] nvarchar(100) NULL,
        [ParentAgentId] int NULL,
        [AgentType] nvarchar(20) NOT NULL,
        [CreditLimitMax] decimal(18,2) NOT NULL,
        [WagerLimitMax] decimal(18,2) NOT NULL,
        [IsActive] bit NOT NULL DEFAULT CAST(1 AS bit),
        [CreatedAt] datetime2 NOT NULL,
        [CreatedBy] nvarchar(50) NOT NULL,
        CONSTRAINT [PK_Agent] PRIMARY KEY ([idAgent]),
        CONSTRAINT [FK_Agent_Agent_ParentAgentId] FOREIGN KEY ([ParentAgentId]) REFERENCES [Agent] ([idAgent]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE TABLE [Customer] (
        [idCustomer] int NOT NULL IDENTITY,
        [LoginName] nvarchar(10) NOT NULL,
        [AlternateLoginName] nvarchar(20) NULL,
        [AgentId] int NOT NULL,
        [IsActive] bit NOT NULL DEFAULT CAST(1 AS bit),
        [Status] nvarchar(20) NOT NULL,
        [OddsFormat] nvarchar(20) NOT NULL,
        [InstantActionEnabled] bit NOT NULL DEFAULT CAST(1 AS bit),
        [Email] nvarchar(200) NULL,
        [Phone] nvarchar(50) NULL,
        [CreatedAt] datetime2 NOT NULL,
        [CreatedBy] nvarchar(50) NOT NULL,
        [UpdatedAt] datetime2 NULL,
        [UpdatedBy] nvarchar(50) NULL,
        CONSTRAINT [PK_Customer] PRIMARY KEY ([idCustomer]),
        CONSTRAINT [FK_Customer_Agent_AgentId] FOREIGN KEY ([AgentId]) REFERENCES [Agent] ([idAgent]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE TABLE [CustomerBalance] (
        [CustomerId] int NOT NULL,
        [CreditLimit] decimal(18,2) NOT NULL,
        [WagerLimit] decimal(18,2) NOT NULL,
        [CurrentBalance] decimal(18,2) NOT NULL,
        [PendingWagerBalance] decimal(18,2) NOT NULL,
        [PendingWagerCount] int NOT NULL,
        [TempCreditAdjustment] decimal(18,2) NOT NULL,
        [TempCreditAdjExpiry] datetime2 NULL,
        [FreePlayBalance] decimal(18,2) NOT NULL,
        [FreePlayPendingBalance] decimal(18,2) NOT NULL,
        [FreePlayPendingCount] int NOT NULL,
        CONSTRAINT [PK_CustomerBalance] PRIMARY KEY ([CustomerId]),
        CONSTRAINT [FK_CustomerBalance_Customer_CustomerId] FOREIGN KEY ([CustomerId]) REFERENCES [Customer] ([idCustomer]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE TABLE [CustomerLimits] (
        [CustomerId] int NOT NULL,
        [MaxStraightWager] decimal(18,2) NOT NULL,
        [MaxParlayWager] decimal(18,2) NOT NULL,
        [MaxParlayPayout] decimal(18,2) NOT NULL,
        [MaxTeaserWager] decimal(18,2) NOT NULL,
        [MaxIfBetWager] decimal(18,2) NOT NULL,
        [MaxParlayLegs] int NOT NULL DEFAULT 8,
        [MinimumWager] int NOT NULL DEFAULT 5,
        [MaxLotteryPick3] decimal(18,2) NOT NULL,
        [MaxLotteryPick4] decimal(18,2) NOT NULL,
        [HardCreditLimit] decimal(18,2) NOT NULL,
        CONSTRAINT [PK_CustomerLimits] PRIMARY KEY ([CustomerId]),
        CONSTRAINT [FK_CustomerLimits_Customer_CustomerId] FOREIGN KEY ([CustomerId]) REFERENCES [Customer] ([idCustomer]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE TABLE [CustomerTransaction] (
        [Id] int NOT NULL IDENTITY,
        [CustomerId] int NOT NULL,
        [AgentId] int NOT NULL,
        [Code] nvarchar(10) NOT NULL,
        [Type] nvarchar(30) NOT NULL,
        [Amount] decimal(18,2) NOT NULL,
        [BalanceBefore] decimal(18,2) NOT NULL,
        [BalanceAfter] decimal(18,2) NOT NULL,
        [Description] nvarchar(255) NULL,
        [Reference] nvarchar(50) NULL,
        [PaymentMethod] nvarchar(50) NULL,
        [EnteredBy] nvarchar(50) NOT NULL,
        [IsVerified] bit NOT NULL,
        [VerifiedAt] datetime2 NULL,
        [TransactionDate] datetime2 NOT NULL,
        [ValueDate] datetime2 NULL,
        [IsCasinoAdjustment] bit NOT NULL,
        CONSTRAINT [PK_CustomerTransaction] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_CustomerTransaction_Customer_CustomerId] FOREIGN KEY ([CustomerId]) REFERENCES [Customer] ([idCustomer]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Agent_LoginName] ON [Agent] ([LoginName]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Agent_ParentAgentId] ON [Agent] ([ParentAgentId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Customer_AgentId] ON [Customer] ([AgentId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Customer_LoginName] ON [Customer] ([LoginName]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_CustomerTransaction_CustomerId] ON [CustomerTransaction] ([CustomerId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260409120000_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_CustomerTransaction_Date] ON [CustomerTransaction] ([TransactionDate]);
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

