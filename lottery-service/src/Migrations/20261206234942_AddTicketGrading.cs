using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LotteryService.Migrations
{
    /// <summary>
    /// Ticket grading: a drawing's result (<c>DrawingDetails.WinningNumbers</c>, <c>ResultPostedAt</c>,
    /// <c>ResultPostedBy</c>) and each ticket's outcome (<c>LotteryTickets.Status</c> 0 pending /
    /// 1 won / 2 lost, <c>Payout</c>, <c>GradedAt</c>). The index on <c>DrawingDetailId</c> becomes
    /// <c>(DrawingDetailId, Status)</c> for grading. Every step is guarded, so the migration also
    /// completes on a database where <c>database/migrations/lottery-service/002_AddTicketGrading.sql</c>
    /// ran first. Rollback refuses (50041) once a result is posted or a ticket graded: it would
    /// forget which tickets were paid.
    /// </summary>
    public partial class AddTicketGrading : Migration
    {
        public const string Id = "20261206234942_AddTicketGrading";

        /// <summary>The error rollback raises while grading data exists.</summary>
        public const int GradedDataError = 50041;

        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Two batches: SQL Server compiles a batch whole, so the index cannot be created in the
            // batch that adds its column.
            migrationBuilder.Sql(AddColumnsSql);
            migrationBuilder.Sql(ReplaceIndexSql);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(DownSql);
        }

        /// <summary>The first batch of <c>002_AddTicketGrading.sql</c>.</summary>
        internal const string AddColumnsSql = """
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
            """;

        /// <summary>The second batch of <c>002_AddTicketGrading.sql</c>.</summary>
        internal const string ReplaceIndexSql = """
            IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.LotteryTickets') AND name = N'IX_LotteryTickets_DrawingDetailId_Status')
                CREATE INDEX [IX_LotteryTickets_DrawingDetailId_Status] ON [dbo].[LotteryTickets] ([DrawingDetailId], [Status]);
            IF EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.LotteryTickets') AND name = N'IX_LotteryTickets_DrawingDetailId')
                DROP INDEX [IX_LotteryTickets_DrawingDetailId] ON [dbo].[LotteryTickets];
            """;

        internal const string DownSql = """
            IF EXISTS (SELECT 1 FROM [dbo].[DrawingDetails] WHERE [WinningNumbers] IS NOT NULL)
               OR EXISTS (SELECT 1 FROM [dbo].[LotteryTickets] WHERE [Status] <> 0)
                THROW 50041, 'AddTicketGrading: results are posted or tickets graded; rolling back would forget which tickets were paid.', 1;

            IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.LotteryTickets') AND name = N'IX_LotteryTickets_DrawingDetailId')
                CREATE INDEX [IX_LotteryTickets_DrawingDetailId] ON [dbo].[LotteryTickets] ([DrawingDetailId]);
            DROP INDEX IF EXISTS [IX_LotteryTickets_DrawingDetailId_Status] ON [dbo].[LotteryTickets];

            ALTER TABLE [dbo].[LotteryTickets] DROP CONSTRAINT IF EXISTS [DF_LotteryTickets_Status];
            ALTER TABLE [dbo].[LotteryTickets] DROP COLUMN IF EXISTS [Status], [Payout], [GradedAt];
            ALTER TABLE [dbo].[DrawingDetails] DROP COLUMN IF EXISTS [WinningNumbers], [ResultPostedAt], [ResultPostedBy];
            """;
    }
}
