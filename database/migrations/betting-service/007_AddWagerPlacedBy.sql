-- =============================================================================
-- betting-service: who placed each wager
-- Same change as the EF migration 20261207041148_AddWagerPlacedBy.
--
--   Wagers.PlacedBy (nvarchar(100) NULL): the login that placed the wager - the
--   customer, its agent, or a ticket writer taking the customer's call (legacy
--   BetMaker records the ticket writer on the ticket). Null for older wagers.
--
-- Run order: 007, after 006. Idempotent.
-- =============================================================================
SET NOCOUNT ON;
SET XACT_ABORT ON;
GO

IF COL_LENGTH(N'dbo.Wagers', N'PlacedBy') IS NULL
    ALTER TABLE [dbo].[Wagers] ADD [PlacedBy] nvarchar(100) NULL;
GO

PRINT '007_AddWagerPlacedBy: done';
GO
