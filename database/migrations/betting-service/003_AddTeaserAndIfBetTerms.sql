-- =============================================================================
-- betting-service: record what teaser and if-bet grading needs
-- Same change as the EF migration 20261206170838_AddTeaserAndIfBetTerms.
--
--   Wagers.TeaserTerms     JSON: the teaser's tie rule and pay card as accepted, e.g.
--                          {"Ties":0,"PayCard":[{"Legs":2,"Price":-110},{"Legs":3,"Price":160}]}
--                          (Ties: 0 push, 1 win, 2 loss; legacy TeaserSpecs.TeaserTies)
--   Wagers.ContinueOnPush  an if-bet continues after a push (legacy ContinueOnPushFlag)
--   WagerItems.LegNumber   the leg's position from 1 (an if-bet plays in this order);
--                          existing legs are numbered by Id within their wager
--   WagerItems.RiskAmount / WinAmount   an if-bet leg's own amounts
--
-- Run order: 003. Idempotent.
-- =============================================================================
SET NOCOUNT ON;
SET XACT_ABORT ON;
GO

IF COL_LENGTH(N'dbo.Wagers', N'ContinueOnPush') IS NULL
BEGIN
    ALTER TABLE [dbo].[Wagers] ADD [ContinueOnPush] bit NOT NULL
        CONSTRAINT [DF_Wagers_ContinueOnPush] DEFAULT CAST(0 AS bit);
    PRINT 'Added Wagers.ContinueOnPush';
END
IF COL_LENGTH(N'dbo.Wagers', N'TeaserTerms') IS NULL
BEGIN
    ALTER TABLE [dbo].[Wagers] ADD [TeaserTerms] nvarchar(max) NULL;
    PRINT 'Added Wagers.TeaserTerms';
END
IF COL_LENGTH(N'dbo.WagerItems', N'LegNumber') IS NULL
BEGIN
    ALTER TABLE [dbo].[WagerItems] ADD [LegNumber] int NOT NULL
        CONSTRAINT [DF_WagerItems_LegNumber] DEFAULT 0;
    PRINT 'Added WagerItems.LegNumber';
END
IF COL_LENGTH(N'dbo.WagerItems', N'RiskAmount') IS NULL
BEGIN
    ALTER TABLE [dbo].[WagerItems] ADD [RiskAmount] decimal(18,2) NULL;
    PRINT 'Added WagerItems.RiskAmount';
END
IF COL_LENGTH(N'dbo.WagerItems', N'WinAmount') IS NULL
BEGIN
    ALTER TABLE [dbo].[WagerItems] ADD [WinAmount] decimal(18,2) NULL;
    PRINT 'Added WagerItems.WinAmount';
END
GO

WITH numbered AS (
    SELECT [LegNumber], ROW_NUMBER() OVER (PARTITION BY [WagerId] ORDER BY [Id]) AS [Position]
    FROM [dbo].[WagerItems])
UPDATE numbered SET [LegNumber] = [Position] WHERE [LegNumber] = 0;

PRINT CONCAT(@@ROWCOUNT, ' wager leg(s) numbered.');
GO
