-- =============================================================================
-- E2E only (CogLottery): a Pick 3 drawing held two hours ago with no result yet,
-- for the lottery-ui results screen spec. Adds one only when no such drawing is
-- waiting, so a local re-run after the spec posted a result gets a fresh one.
-- =============================================================================
SET NOCOUNT ON;

DECLARE @Pick3Id INT = (SELECT Id FROM LotteryGames WHERE GameType = 1);

IF NOT EXISTS (
    SELECT 1 FROM DrawingDetails
    WHERE Name = N'E2E Held Draw' AND WinningNumbers IS NULL
      AND DrawingDate <= SYSUTCDATETIME() AND DrawingDate >= DATEADD(DAY, -1, SYSUTCDATETIME()))
    INSERT INTO DrawingDetails (LotteryGameId, Name, DrawingDate, TimeZoneId, MinutesToDraw, IsActive)
    VALUES (@Pick3Id, N'E2E Held Draw', DATEADD(HOUR, -2, SYSUTCDATETIME()), 'UTC', 5, 1);
