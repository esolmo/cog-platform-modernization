-- =============================================================================
-- lottery-service: game prize multipliers
-- Same change as the EF migration 20261207004042_AddGamePrizes.
--
--   LotteryGames.StraightPrizeMultiplier  prize per unit staked on a straight pick (default 100)
--   LotteryGames.BoxedPrizeMultiplier     prize per unit of each boxed permutation's share (default 100)
--   LotteryGames.PrizesUpdatedAt/By       who changed them last
--
-- 100 is the multiplier that was hard-coded, so existing games pay what they paid.
-- Tickets keep the prize stored at purchase.
--
-- Run order: 004, after 003. Idempotent.
-- =============================================================================
SET NOCOUNT ON;
SET XACT_ABORT ON;
GO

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
GO

PRINT 'lottery-service 004_AddGamePrizes applied.';
GO
