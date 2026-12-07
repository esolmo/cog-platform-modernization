-- =============================================================================
-- lottery-service: result corrections
-- Same change as the EF migration 20261207002627_AddResultCorrections.
--
--   DrawingDetails.ResultVersion   0 before a result, 1 once posted, +1 per correction
--   LotteryTickets.GradedVersion   the result version a ticket's Status/Payout reflect
--   DrawingResultCorrections       who corrected which result, from what, to what and why
--
-- Existing results become version 1 and graded tickets graded under it.
--
-- Run order: 003, after 002. Idempotent.
-- =============================================================================
SET NOCOUNT ON;
SET XACT_ABORT ON;
GO

IF COL_LENGTH(N'dbo.DrawingDetails', N'ResultVersion') IS NULL
    ALTER TABLE [dbo].[DrawingDetails]
        ADD [ResultVersion] int NOT NULL CONSTRAINT [DF_DrawingDetails_ResultVersion] DEFAULT (0);
IF COL_LENGTH(N'dbo.LotteryTickets', N'GradedVersion') IS NULL
    ALTER TABLE [dbo].[LotteryTickets]
        ADD [GradedVersion] int NOT NULL CONSTRAINT [DF_LotteryTickets_GradedVersion] DEFAULT (0);
GO

UPDATE [dbo].[DrawingDetails] SET [ResultVersion] = 1
    WHERE [WinningNumbers] IS NOT NULL AND [ResultVersion] = 0;
UPDATE [dbo].[LotteryTickets] SET [GradedVersion] = 1
    WHERE [Status] <> 0 AND [GradedVersion] = 0;

IF OBJECT_ID(N'dbo.DrawingResultCorrections', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[DrawingResultCorrections] (
        [Id]              bigint IDENTITY NOT NULL CONSTRAINT [PK_DrawingResultCorrections] PRIMARY KEY,
        [DrawingDetailId] bigint NOT NULL
            CONSTRAINT [FK_DrawingResultCorrections_DrawingDetails_DrawingDetailId]
            REFERENCES [dbo].[DrawingDetails] ([Id]),
        [ResultVersion]   int NOT NULL,
        [PreviousNumbers] nvarchar(4) NOT NULL,
        [NewNumbers]      nvarchar(4) NOT NULL,
        [Reason]          nvarchar(500) NOT NULL,
        [CorrectedBy]     nvarchar(100) NOT NULL,
        [CorrectedAt]     datetime2 NOT NULL);
    CREATE UNIQUE INDEX [IX_DrawingResultCorrections_DrawingDetailId_ResultVersion]
        ON [dbo].[DrawingResultCorrections] ([DrawingDetailId], [ResultVersion]);
END;
GO

PRINT 'lottery-service 003_AddResultCorrections applied.';
GO
