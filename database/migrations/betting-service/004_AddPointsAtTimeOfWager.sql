-- =============================================================================
-- betting-service: the spread or total each wager leg was accepted at (WagerItems.PointsAtTimeOfWager)
-- Generated with `dotnet ef migrations script 20261205150000_DropAccountsCopies 20261206090000_AddPointsAtTimeOfWager --idempotent`.
-- Run order: 004. Idempotent. Run with sqlcmd -b -I.
-- =============================================================================
BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261206090000_AddPointsAtTimeOfWager'
)
BEGIN
    IF COL_LENGTH(N'dbo.WagerItems', N'PointsAtTimeOfWager') IS NULL
        ALTER TABLE [dbo].[WagerItems] ADD [PointsAtTimeOfWager] decimal(6,2) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261206090000_AddPointsAtTimeOfWager'
)
BEGIN
    EXEC(N'
    UPDATE i
    SET i.[PointsAtTimeOfWager] = CASE i.[ItemType] WHEN 1 THEN l.[Spread] WHEN 3 THEN l.[Total] END
    FROM [dbo].[WagerItems] i
    JOIN [dbo].[LineSets] l ON l.[GamePeriodId] = i.[GamePeriodId]
    WHERE i.[Status] = 1 AND i.[ItemType] IN (1, 3) AND i.[PointsAtTimeOfWager] IS NULL;
    ');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261206090000_AddPointsAtTimeOfWager'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261206090000_AddPointsAtTimeOfWager', N'10.0.15');
END;

COMMIT;
GO

