-- =============================================================================
-- lottery-service: straight and boxed prize multipliers per game (default 100) and who changed them.
-- Its rollback refuses (50043) once a game's prizes have been changed.
-- Generated with `dotnet ef migrations script 20261207002627_AddResultCorrections 20261207004042_AddGamePrizes --idempotent`.
-- Run order: 005. Idempotent. Run with sqlcmd -b -I.
-- =============================================================================
BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261207004042_AddGamePrizes'
)
BEGIN
    IF COL_LENGTH(N'dbo.LotteryGames', N'StraightPrizeMultiplier') IS NULL
        ALTER TABLE [dbo].[LotteryGames]
            ADD [StraightPrizeMultiplier] decimal(9,2) NOT NULL
                CONSTRAINT [DF_LotteryGames_StraightPrizeMultiplier] DEFAULT (100);
    IF COL_LENGTH(N'dbo.LotteryGames', N'BoxedPrizeMultiplier') IS NULL
        ALTER TABLE [dbo].[LotteryGames]
            ADD [BoxedPrizeMultiplier] decimal(9,2) NOT NULL
                CONSTRAINT [DF_LotteryGames_BoxedPrizeMultiplier] DEFAULT (100);
    IF COL_LENGTH(N'dbo.LotteryGames', N'PrizesUpdatedAt') IS NULL
        ALTER TABLE [dbo].[LotteryGames] ADD [PrizesUpdatedAt] datetime2 NULL;
    IF COL_LENGTH(N'dbo.LotteryGames', N'PrizesUpdatedBy') IS NULL
        ALTER TABLE [dbo].[LotteryGames] ADD [PrizesUpdatedBy] nvarchar(100) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261207004042_AddGamePrizes'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261207004042_AddGamePrizes', N'10.0.15');
END;

COMMIT;
GO

