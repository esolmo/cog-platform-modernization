-- =============================================================================
-- accounts-service: agent commission, casino limits and settle figure; AgentDistribution,
-- CustomerComment, CustomerFreePlay and CustomerPermissions
-- Generated with `dotnet ef migrations script 20260410215531_SyncModel 20260415194247_AddAgentCommissionAndCustomerExtensions --idempotent`.
-- Run order: 003. Idempotent. Run with sqlcmd -b -I.
-- =============================================================================
BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260415194247_AddAgentCommissionAndCustomerExtensions'
)
BEGIN
    ALTER TABLE [CustomerLimits] ADD [CasinoCreditLimit] decimal(18,2) NOT NULL DEFAULT 0.0;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260415194247_AddAgentCommissionAndCustomerExtensions'
)
BEGIN
    ALTER TABLE [CustomerLimits] ADD [CasinoWagerLimit] decimal(18,2) NOT NULL DEFAULT 0.0;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260415194247_AddAgentCommissionAndCustomerExtensions'
)
BEGIN
    ALTER TABLE [CustomerLimits] ADD [SettleFigure] decimal(18,2) NOT NULL DEFAULT 0.0;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260415194247_AddAgentCommissionAndCustomerExtensions'
)
BEGIN
    ALTER TABLE [Agent] ADD [CommissionRate] decimal(8,4) NOT NULL DEFAULT 0.0;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260415194247_AddAgentCommissionAndCustomerExtensions'
)
BEGIN
    ALTER TABLE [Agent] ADD [CommissionType] nvarchar(30) NOT NULL DEFAULT N'';
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260415194247_AddAgentCommissionAndCustomerExtensions'
)
BEGIN
    CREATE TABLE [AgentDistribution] (
        [Id] int NOT NULL IDENTITY,
        [AgentId] int NOT NULL,
        [WeekEnding] datetime2 NOT NULL,
        [WinAmount] decimal(18,2) NOT NULL,
        [LossAmount] decimal(18,2) NOT NULL,
        [NetAmount] decimal(18,2) NOT NULL,
        [CasinoWinAmount] decimal(18,2) NOT NULL,
        [CasinoLossAmount] decimal(18,2) NOT NULL,
        [CasinoFeeAmount] decimal(18,2) NOT NULL,
        [LiveDealerWin] decimal(18,2) NOT NULL,
        [LiveDealerLoss] decimal(18,2) NOT NULL,
        [LiveDealerFee] decimal(18,2) NOT NULL,
        [CreditAdjustments] decimal(18,2) NOT NULL,
        [DebitAdjustments] decimal(18,2) NOT NULL,
        [CommissionType] nvarchar(30) NOT NULL,
        [CommissionRate] decimal(8,4) NOT NULL,
        [CommissionAmount] decimal(18,2) NOT NULL,
        [PreviousMakeup] decimal(18,2) NOT NULL,
        [NewMakeup] decimal(18,2) NOT NULL,
        [HeadCountFee] decimal(18,2) NOT NULL,
        [ActivePlayerCount] int NOT NULL,
        [NewBalance] decimal(18,2) NOT NULL,
        [IsConfirmed] bit NOT NULL,
        [CalculatedAt] datetime2 NOT NULL,
        [ConfirmedAt] datetime2 NULL,
        [CalculatedBy] nvarchar(50) NOT NULL,
        CONSTRAINT [PK_AgentDistribution] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_AgentDistribution_Agent_AgentId] FOREIGN KEY ([AgentId]) REFERENCES [Agent] ([idAgent]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260415194247_AddAgentCommissionAndCustomerExtensions'
)
BEGIN
    CREATE TABLE [CustomerComment] (
        [Id] int NOT NULL IDENTITY,
        [CustomerId] int NOT NULL,
        [Body] nvarchar(2000) NOT NULL,
        [VisibleToCustomer] bit NOT NULL,
        [VisibleToAgent] bit NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        [CreatedBy] nvarchar(50) NOT NULL,
        CONSTRAINT [PK_CustomerComment] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_CustomerComment_Customer_CustomerId] FOREIGN KEY ([CustomerId]) REFERENCES [Customer] ([idCustomer]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260415194247_AddAgentCommissionAndCustomerExtensions'
)
BEGIN
    CREATE TABLE [CustomerFreePlay] (
        [Id] int NOT NULL IDENTITY,
        [CustomerId] int NOT NULL,
        [Amount] decimal(18,2) NOT NULL,
        [Description] nvarchar(200) NOT NULL,
        [IssuedAt] datetime2 NOT NULL,
        [IssuedBy] nvarchar(50) NOT NULL,
        [ExpiresAt] datetime2 NULL,
        [IsRedeemed] bit NOT NULL,
        [RedeemedAt] datetime2 NULL,
        [RedeemedAmount] decimal(18,2) NOT NULL,
        CONSTRAINT [PK_CustomerFreePlay] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_CustomerFreePlay_Customer_CustomerId] FOREIGN KEY ([CustomerId]) REFERENCES [Customer] ([idCustomer]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260415194247_AddAgentCommissionAndCustomerExtensions'
)
BEGIN
    CREATE TABLE [CustomerPermissions] (
        [CustomerId] int NOT NULL,
        [WebSportsEnabled] bit NOT NULL,
        [CallInEnabled] bit NOT NULL,
        [InternetEnabled] bit NOT NULL,
        [RacebookEnabled] bit NOT NULL,
        [CasinoEnabled] bit NOT NULL,
        [LotteryEnabled] bit NOT NULL,
        [LiveDealerEnabled] bit NOT NULL,
        [HorseEnabled] bit NOT NULL,
        [ParlayEnabled] bit NOT NULL,
        [TeaserEnabled] bit NOT NULL,
        [IfBetEnabled] bit NOT NULL,
        [ReverseEnabled] bit NOT NULL,
        [AccountLocked] bit NOT NULL,
        [ReceiveAlerts] bit NOT NULL,
        [UpdatedAt] datetime2 NOT NULL,
        [UpdatedBy] nvarchar(50) NOT NULL,
        CONSTRAINT [PK_CustomerPermissions] PRIMARY KEY ([CustomerId]),
        CONSTRAINT [FK_CustomerPermissions_Customer_CustomerId] FOREIGN KEY ([CustomerId]) REFERENCES [Customer] ([idCustomer]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260415194247_AddAgentCommissionAndCustomerExtensions'
)
BEGIN
    CREATE UNIQUE INDEX [IX_AgentDistribution_AgentId_WeekEnding] ON [AgentDistribution] ([AgentId], [WeekEnding]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260415194247_AddAgentCommissionAndCustomerExtensions'
)
BEGIN
    CREATE INDEX [IX_CustomerComment_CustomerId] ON [CustomerComment] ([CustomerId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260415194247_AddAgentCommissionAndCustomerExtensions'
)
BEGIN
    CREATE INDEX [IX_CustomerFreePlay_CustomerId] ON [CustomerFreePlay] ([CustomerId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260415194247_AddAgentCommissionAndCustomerExtensions'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20260415194247_AddAgentCommissionAndCustomerExtensions', N'10.0.15');
END;

COMMIT;
GO

