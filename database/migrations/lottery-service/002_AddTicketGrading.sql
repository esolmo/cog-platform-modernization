-- =============================================================================
-- lottery-service: ticket grading
-- Same change as the EF migration 20261206234942_AddTicketGrading.
--
--   DrawingDetails.WinningNumbers  the drawn digits in order ("123" / "1234"); NULL until
--                                  posted, never changed afterwards
--   DrawingDetails.ResultPostedAt  when the result was posted (UTC)
--   DrawingDetails.ResultPostedBy  who posted it
--   LotteryTickets.Status          0 pending, 1 won, 2 lost
--   LotteryTickets.Payout          amount credited (0 when lost; NULL while pending)
--   LotteryTickets.GradedAt        when the ticket was graded (UTC)
--
-- IX_LotteryTickets_DrawingDetailId becomes (DrawingDetailId, Status), for grading.
--
-- Run order: 002, after 001. Idempotent.
-- =============================================================================
SET NOCOUNT ON;
SET XACT_ABORT ON;
GO

IF COL_LENGTH(N'dbo.DrawingDetails', N'WinningNumbers') IS NULL
    ALTER TABLE [dbo].[DrawingDetails] ADD [WinningNumbers] nvarchar(4) NULL;
IF COL_LENGTH(N'dbo.DrawingDetails', N'ResultPostedAt') IS NULL
    ALTER TABLE [dbo].[DrawingDetails] ADD [ResultPostedAt] datetime2 NULL;
IF COL_LENGTH(N'dbo.DrawingDetails', N'ResultPostedBy') IS NULL
    ALTER TABLE [dbo].[DrawingDetails] ADD [ResultPostedBy] nvarchar(100) NULL;

IF COL_LENGTH(N'dbo.LotteryTickets', N'Status') IS NULL
    ALTER TABLE [dbo].[LotteryTickets]
        ADD [Status] int NOT NULL CONSTRAINT [DF_LotteryTickets_Status] DEFAULT (0);
IF COL_LENGTH(N'dbo.LotteryTickets', N'Payout') IS NULL
    ALTER TABLE [dbo].[LotteryTickets] ADD [Payout] decimal(18,2) NULL;
IF COL_LENGTH(N'dbo.LotteryTickets', N'GradedAt') IS NULL
    ALTER TABLE [dbo].[LotteryTickets] ADD [GradedAt] datetime2 NULL;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.LotteryTickets') AND name = N'IX_LotteryTickets_DrawingDetailId_Status')
    CREATE INDEX [IX_LotteryTickets_DrawingDetailId_Status] ON [dbo].[LotteryTickets] ([DrawingDetailId], [Status]);
IF EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.LotteryTickets') AND name = N'IX_LotteryTickets_DrawingDetailId')
    DROP INDEX [IX_LotteryTickets_DrawingDetailId] ON [dbo].[LotteryTickets];
GO

PRINT 'lottery-service 002_AddTicketGrading applied.';
GO
