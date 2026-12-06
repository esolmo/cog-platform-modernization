-- =============================================================================
-- betting-service: record the points a wager leg was accepted at
-- Same change as the EF migration 20261206090000_AddPointsAtTimeOfWager.
--
-- WagerItems.PointsAtTimeOfWager holds the home team's spread (spread legs) or the total
-- (total legs); NULL for moneylines. Grading uses it instead of the game's current line,
-- which can move after a wager is placed.
--
-- Pending legs placed before this change are filled from the current line (the closest value
-- still known). Legs whose line has no value stay NULL and are graded no action.
-- Run order: 002. Idempotent.
-- =============================================================================
SET NOCOUNT ON;
SET XACT_ABORT ON;
GO

IF COL_LENGTH(N'dbo.WagerItems', N'PointsAtTimeOfWager') IS NULL
BEGIN
    ALTER TABLE [dbo].[WagerItems] ADD [PointsAtTimeOfWager] decimal(6,2) NULL;
    PRINT 'Added WagerItems.PointsAtTimeOfWager';
END
GO

-- ItemType 1 = Spread, 3 = Total; Status 1 = Pending.
UPDATE i
SET i.[PointsAtTimeOfWager] = CASE i.[ItemType] WHEN 1 THEN l.[Spread] WHEN 3 THEN l.[Total] END
FROM [dbo].[WagerItems] i
JOIN [dbo].[LineSets] l ON l.[GamePeriodId] = i.[GamePeriodId]
WHERE i.[Status] = 1 AND i.[ItemType] IN (1, 3) AND i.[PointsAtTimeOfWager] IS NULL;

PRINT CONCAT(@@ROWCOUNT, ' pending wager leg(s) filled from the current line.');
GO
