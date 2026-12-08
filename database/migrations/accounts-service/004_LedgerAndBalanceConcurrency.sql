-- =============================================================================
-- accounts-service: the LedgerOperation ledger (one row per reference) and a concurrency
-- token on CustomerBalance
-- Generated with `dotnet ef migrations script 20260415194247_AddAgentCommissionAndCustomerExtensions 20261205120000_LedgerAndBalanceConcurrency --idempotent`.
-- Run order: 004. Idempotent. Run with sqlcmd -b -I.
-- =============================================================================
BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261205120000_LedgerAndBalanceConcurrency'
)
BEGIN
    ALTER TABLE [CustomerBalance] ADD [Version] uniqueidentifier NOT NULL DEFAULT (NEWID());
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261205120000_LedgerAndBalanceConcurrency'
)
BEGIN
    CREATE TABLE [LedgerOperation] (
        [Id] bigint NOT NULL IDENTITY,
        [Reference] nvarchar(100) NOT NULL,
        [CustomerId] int NOT NULL,
        [Kind] int NOT NULL,
        [Status] int NOT NULL,
        [Amount] decimal(18,2) NOT NULL,
        [SettledNetAmount] decimal(18,2) NULL,
        [Source] nvarchar(50) NOT NULL,
        [Description] nvarchar(500) NULL,
        [TransactionId] int NULL,
        [CreatedAt] datetime2 NOT NULL,
        [CreatedBy] nvarchar(100) NOT NULL,
        [ResolvedAt] datetime2 NULL,
        CONSTRAINT [PK_LedgerOperation] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_LedgerOperation_Customer_CustomerId] FOREIGN KEY ([CustomerId]) REFERENCES [Customer] ([idCustomer]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261205120000_LedgerAndBalanceConcurrency'
)
BEGIN
    CREATE INDEX [IX_LedgerOperation_CustomerId_Status] ON [LedgerOperation] ([CustomerId], [Status]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261205120000_LedgerAndBalanceConcurrency'
)
BEGIN
    CREATE UNIQUE INDEX [IX_LedgerOperation_Reference] ON [LedgerOperation] ([Reference]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261205120000_LedgerAndBalanceConcurrency'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261205120000_LedgerAndBalanceConcurrency', N'10.0.15');
END;

COMMIT;
GO

