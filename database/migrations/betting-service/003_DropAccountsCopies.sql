-- =============================================================================
-- betting-service: drops betting's copies of agents and customers (finding #20, phase 3).
-- Refuses (50022) while the old Transactions table has rows.
-- Generated with `dotnet ef migrations script 20261205120000_AccountsServiceIds 20261205150000_DropAccountsCopies --idempotent`.
-- Run order: 003. Idempotent. Run with sqlcmd -b -I.
-- =============================================================================
BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261205150000_DropAccountsCopies'
)
BEGIN
    IF EXISTS (SELECT 1 FROM [Transactions])
        THROW 50022, 'DropAccountsCopies: betting Transactions has rows. Move them to the accounts-service ledger before dropping. See docs/plans/finding-20-single-source-of-truth.md, phase 3.', 1;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261205150000_DropAccountsCopies'
)
BEGIN
    DROP TABLE [AgentPermissions];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261205150000_DropAccountsCopies'
)
BEGIN
    DROP TABLE [CustomerBalances];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261205150000_DropAccountsCopies'
)
BEGIN
    DROP TABLE [CustomerLimits];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261205150000_DropAccountsCopies'
)
BEGIN
    DROP TABLE [Transactions];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261205150000_DropAccountsCopies'
)
BEGIN
    DROP TABLE [Customers];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261205150000_DropAccountsCopies'
)
BEGIN
    DROP TABLE [Agents];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261205150000_DropAccountsCopies'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261205150000_DropAccountsCopies', N'10.0.15');
END;

COMMIT;
GO

