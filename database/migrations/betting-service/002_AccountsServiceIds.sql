-- =============================================================================
-- betting-service: wagers and line shades use accounts-service ids (finding #20, phase 2):
-- drops their foreign keys to betting's copies, adds Wagers.CustomerLoginName.
-- Refuses (50020) while Wagers or LineShades hold rows.
-- Generated with `dotnet ef migrations script 20260409120000_InitialCreate 20261205120000_AccountsServiceIds --idempotent`.
-- Run order: 002. Idempotent. Run with sqlcmd -b -I.
-- =============================================================================
BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261205120000_AccountsServiceIds'
)
BEGIN
    IF EXISTS (SELECT 1 FROM [Wagers]) OR EXISTS (SELECT 1 FROM [LineShades])
        THROW 50020, 'AccountsServiceIds: Wagers/LineShades hold betting-service ids. Clear them (no real data exists) or map them by login name before migrating. See docs/plans/finding-20-single-source-of-truth.md, phase 2.', 1;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261205120000_AccountsServiceIds'
)
BEGIN
    ALTER TABLE [Wagers] DROP CONSTRAINT [FK_Wagers_Customers_CustomerId];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261205120000_AccountsServiceIds'
)
BEGIN
    ALTER TABLE [LineShades] DROP CONSTRAINT [FK_LineShades_Agents_AgentId];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261205120000_AccountsServiceIds'
)
BEGIN
    ALTER TABLE [Wagers] ADD [CustomerLoginName] nvarchar(100) NOT NULL DEFAULT N'';
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261205120000_AccountsServiceIds'
)
BEGIN
    CREATE INDEX [IX_Wagers_AgentId_Status] ON [Wagers] ([AgentId], [Status]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261205120000_AccountsServiceIds'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261205120000_AccountsServiceIds', N'10.0.15');
END;

COMMIT;
GO

