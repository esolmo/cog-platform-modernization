-- =============================================================================
-- betting-service: teaser terms, if-bet continue-on-push, leg order and per-leg amounts
-- Generated with `dotnet ef migrations script 20261206090000_AddPointsAtTimeOfWager 20261206170838_AddTeaserAndIfBetTerms --idempotent`.
-- Run order: 005. Idempotent. Run with sqlcmd -b -I.
-- =============================================================================
BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261206170838_AddTeaserAndIfBetTerms'
)
BEGIN
    IF COL_LENGTH(N'dbo.Wagers', N'ContinueOnPush') IS NULL
        ALTER TABLE [dbo].[Wagers] ADD [ContinueOnPush] bit NOT NULL
            CONSTRAINT [DF_Wagers_ContinueOnPush] DEFAULT CAST(0 AS bit);
    IF COL_LENGTH(N'dbo.Wagers', N'TeaserTerms') IS NULL
        ALTER TABLE [dbo].[Wagers] ADD [TeaserTerms] nvarchar(max) NULL;
    IF COL_LENGTH(N'dbo.WagerItems', N'LegNumber') IS NULL
        ALTER TABLE [dbo].[WagerItems] ADD [LegNumber] int NOT NULL
            CONSTRAINT [DF_WagerItems_LegNumber] DEFAULT 0;
    IF COL_LENGTH(N'dbo.WagerItems', N'RiskAmount') IS NULL
        ALTER TABLE [dbo].[WagerItems] ADD [RiskAmount] decimal(18,2) NULL;
    IF COL_LENGTH(N'dbo.WagerItems', N'WinAmount') IS NULL
        ALTER TABLE [dbo].[WagerItems] ADD [WinAmount] decimal(18,2) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261206170838_AddTeaserAndIfBetTerms'
)
BEGIN
    EXEC(N'
    WITH numbered AS (
        SELECT [LegNumber], ROW_NUMBER() OVER (PARTITION BY [WagerId] ORDER BY [Id]) AS [Position]
        FROM [dbo].[WagerItems])
    UPDATE numbered SET [LegNumber] = [Position] WHERE [LegNumber] = 0;
    ');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261206170838_AddTeaserAndIfBetTerms'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261206170838_AddTeaserAndIfBetTerms', N'10.0.15');
END;

COMMIT;
GO

