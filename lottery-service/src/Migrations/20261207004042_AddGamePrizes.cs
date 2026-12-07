using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LotteryService.Migrations
{
    /// <summary>
    /// Game prize multipliers: <c>LotteryGames.StraightPrizeMultiplier</c> and
    /// <c>BoxedPrizeMultiplier</c> (default 100, the value that was hard-coded) and who changed them
    /// last. Every step is guarded, so the migration also completes on a database where
    /// <c>database/migrations/lottery-service/004_AddGamePrizes.sql</c> ran first. Rollback
    /// refuses (50043) once a game's prizes have been changed.
    /// </summary>
    public partial class AddGamePrizes : Migration
    {
        public const string Id = "20261207004042_AddGamePrizes";

        /// <summary>The error rollback raises once a game's prizes have been changed.</summary>
        public const int ChangedPrizesError = 50043;

        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(AddColumnsSql);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF COL_LENGTH(N'dbo.LotteryGames', N'PrizesUpdatedAt') IS NOT NULL
                   AND EXISTS (SELECT 1 FROM [dbo].[LotteryGames] WHERE [PrizesUpdatedAt] IS NOT NULL)
                    THROW 50043, 'AddGamePrizes: game prizes have been changed; rolling back would put every game back to 100x.', 1;

                ALTER TABLE [dbo].[LotteryGames] DROP CONSTRAINT IF EXISTS [DF_LotteryGames_StraightPrizeMultiplier];
                ALTER TABLE [dbo].[LotteryGames] DROP COLUMN IF EXISTS [StraightPrizeMultiplier];
                ALTER TABLE [dbo].[LotteryGames] DROP CONSTRAINT IF EXISTS [DF_LotteryGames_BoxedPrizeMultiplier];
                ALTER TABLE [dbo].[LotteryGames] DROP COLUMN IF EXISTS [BoxedPrizeMultiplier];
                ALTER TABLE [dbo].[LotteryGames] DROP COLUMN IF EXISTS [PrizesUpdatedAt];
                ALTER TABLE [dbo].[LotteryGames] DROP COLUMN IF EXISTS [PrizesUpdatedBy];
                """);
        }

        /// <summary>The body of <c>004_AddGamePrizes.sql</c>.</summary>
        internal const string AddColumnsSql = """
            IF COL_LENGTH(N'dbo.LotteryGames', N'StraightPrizeMultiplier') IS NULL
                ALTER TABLE [dbo].[LotteryGames]
                    ADD [StraightPrizeMultiplier] decimal(9,2) NOT NULL
                        CONSTRAINT [DF_LotteryGames_StraightPrizeMultiplier] DEFAULT (100);
            IF COL_LENGTH(N'dbo.LotteryGames', N'BoxedPrizeMultiplier') IS NULL
                ALTER TABLE [dbo].[LotteryGames]
                    ADD [BoxedPrizeMultiplier] decimal(9,2) NOT NULL
                        CONSTRAINT [DF_LotteryGames_BoxedPrizeMultiplier] DEFAULT (100);
            IF COL_LENGTH(N'dbo.LotteryGames', N'PrizesUpdatedAt') IS NULL
                ALTER TABLE [dbo].[LotteryGames] ADD [PrizesUpdatedAt] datetime2 NULL;
            IF COL_LENGTH(N'dbo.LotteryGames', N'PrizesUpdatedBy') IS NULL
                ALTER TABLE [dbo].[LotteryGames] ADD [PrizesUpdatedBy] nvarchar(100) NULL;
            """;
    }
}
