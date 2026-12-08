-- =============================================================================
-- lottery-service: result versions and the correction history (existing results become version 1).
-- Its rollback refuses (50042) once a result has been corrected.
-- Generated with `dotnet ef migrations script 20261206234942_AddTicketGrading 20261207002627_AddResultCorrections --idempotent`.
-- Run order: 004. Idempotent. Run with sqlcmd -b -I.
-- =============================================================================
BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261207002627_AddResultCorrections'
)
BEGIN
    IF COL_LENGTH(N'dbo.DrawingDetails', N'ResultVersion') IS NULL
        ALTER TABLE [dbo].[DrawingDetails]
            ADD [ResultVersion] int NOT NULL CONSTRAINT [DF_DrawingDetails_ResultVersion] DEFAULT (0);
    IF COL_LENGTH(N'dbo.LotteryTickets', N'GradedVersion') IS NULL
        ALTER TABLE [dbo].[LotteryTickets]
            ADD [GradedVersion] int NOT NULL CONSTRAINT [DF_LotteryTickets_GradedVersion] DEFAULT (0);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261207002627_AddResultCorrections'
)
BEGIN
    EXEC(N'
    UPDATE [dbo].[DrawingDetails] SET [ResultVersion] = 1
        WHERE [WinningNumbers] IS NOT NULL AND [ResultVersion] = 0;
    UPDATE [dbo].[LotteryTickets] SET [GradedVersion] = 1
        WHERE [Status] <> 0 AND [GradedVersion] = 0;
    ');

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
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261207002627_AddResultCorrections'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261207002627_AddResultCorrections', N'10.0.15');
END;

COMMIT;
GO

