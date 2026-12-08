using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LotteryService.Migrations
{
    /// <summary>
    /// Result corrections: <c>DrawingDetails.ResultVersion</c> (1 for a posted result, +1 per
    /// correction), <c>LotteryTickets.GradedVersion</c> (the version a ticket's grading reflects)
    /// and the <c>DrawingResultCorrections</c> history. Existing results become version 1 and graded
    /// tickets graded under it. Every step is guarded, so the migration also completes on a
    /// database where <c>database/migrations/lottery-service/003_AddResultCorrections.sql</c> ran
    /// first. Rollback refuses (50042) once a result has been corrected.
    /// </summary>
    public partial class AddResultCorrections : Migration
    {
        public const string Id = "20261207002627_AddResultCorrections";

        /// <summary>The error rollback raises once a correction exists.</summary>
        public const int CorrectedResultsError = 50042;

        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The backfill uses the new columns through dynamic SQL: in the idempotent deploy script
            // both steps share a batch, and SQL Server compiles a batch before running it.
            migrationBuilder.Sql(AddColumnsSql);
            migrationBuilder.Sql(BackfillAndHistorySql);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF OBJECT_ID(N'dbo.DrawingResultCorrections', N'U') IS NOT NULL
                   AND EXISTS (SELECT 1 FROM [dbo].[DrawingResultCorrections])
                    THROW 50042, 'AddResultCorrections: results have been corrected; rolling back would lose the correction history and versions.', 1;

                DROP TABLE IF EXISTS [dbo].[DrawingResultCorrections];
                ALTER TABLE [dbo].[LotteryTickets] DROP CONSTRAINT IF EXISTS [DF_LotteryTickets_GradedVersion];
                ALTER TABLE [dbo].[LotteryTickets] DROP COLUMN IF EXISTS [GradedVersion];
                ALTER TABLE [dbo].[DrawingDetails] DROP CONSTRAINT IF EXISTS [DF_DrawingDetails_ResultVersion];
                ALTER TABLE [dbo].[DrawingDetails] DROP COLUMN IF EXISTS [ResultVersion];
                """);
        }

        /// <summary>The first batch of <c>003_AddResultCorrections.sql</c>.</summary>
        internal const string AddColumnsSql = """
            IF COL_LENGTH(N'dbo.DrawingDetails', N'ResultVersion') IS NULL
                ALTER TABLE [dbo].[DrawingDetails]
                    ADD [ResultVersion] int NOT NULL CONSTRAINT [DF_DrawingDetails_ResultVersion] DEFAULT (0);
            IF COL_LENGTH(N'dbo.LotteryTickets', N'GradedVersion') IS NULL
                ALTER TABLE [dbo].[LotteryTickets]
                    ADD [GradedVersion] int NOT NULL CONSTRAINT [DF_LotteryTickets_GradedVersion] DEFAULT (0);
            """;

        /// <summary>The second batch of <c>003_AddResultCorrections.sql</c>, its backfill as dynamic SQL.</summary>
        internal const string BackfillAndHistorySql = """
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
            """;
    }
}
