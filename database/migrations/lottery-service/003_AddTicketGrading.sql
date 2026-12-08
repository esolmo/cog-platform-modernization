-- =============================================================================
-- lottery-service: winning numbers on drawings; ticket status, payout and grading time.
-- Its rollback refuses (50041) once a result is posted or a ticket graded.
-- Generated with `dotnet ef migrations script 20260716221027_WidenTicketDescription 20261206234942_AddTicketGrading --idempotent`.
-- Run order: 003. Idempotent. Run with sqlcmd -b -I.
-- =============================================================================
BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261206234942_AddTicketGrading'
)
BEGIN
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
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261206234942_AddTicketGrading'
)
BEGIN
    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.LotteryTickets') AND name = N'IX_LotteryTickets_DrawingDetailId_Status')
        CREATE INDEX [IX_LotteryTickets_DrawingDetailId_Status] ON [dbo].[LotteryTickets] ([DrawingDetailId], [Status]);
    IF EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.LotteryTickets') AND name = N'IX_LotteryTickets_DrawingDetailId')
        DROP INDEX [IX_LotteryTickets_DrawingDetailId] ON [dbo].[LotteryTickets];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261206234942_AddTicketGrading'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261206234942_AddTicketGrading', N'10.0.15');
END;

COMMIT;
GO

