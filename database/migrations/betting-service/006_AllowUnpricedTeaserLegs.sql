-- =============================================================================
-- betting-service: teaser legs without a posted price
-- Same change as the EF migration 20261206231804_AllowUnpricedTeaserLegs.
--
--   WagerItems.LineAtTimeOfWager becomes NULL-able. It is null only for a teaser leg
--   on a spread or total with no posted price: a teaser pays from its pay card
--   (TeaserSpecs / Wagers.TeaserTerms), never from its legs' prices.
--
-- Run order: 006, after 005. Idempotent.
-- =============================================================================
SET NOCOUNT ON;
SET XACT_ABORT ON;
GO

IF EXISTS (SELECT 1 FROM sys.columns
           WHERE object_id = OBJECT_ID(N'dbo.WagerItems') AND name = N'LineAtTimeOfWager' AND is_nullable = 0)
    ALTER TABLE [dbo].[WagerItems] ALTER COLUMN [LineAtTimeOfWager] decimal(8,2) NULL;
GO

PRINT '006_AllowUnpricedTeaserLegs: done';
GO
