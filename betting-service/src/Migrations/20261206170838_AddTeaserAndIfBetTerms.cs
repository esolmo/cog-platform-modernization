using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BettingService.Migrations
{
    /// <summary>
    /// Records what teaser and if-bet grading needs, as accepted with the wager:
    /// <list type="bullet">
    ///   <item><c>Wagers.TeaserTerms</c> (JSON): the teaser's tie rule and pay card.</item>
    ///   <item><c>Wagers.ContinueOnPush</c>: whether an if-bet continues after a push.</item>
    ///   <item><c>WagerItems.LegNumber</c>: the leg's position (an if-bet plays in this order);
    ///         existing legs are numbered by id within their wager.</item>
    ///   <item><c>WagerItems.RiskAmount</c> / <c>WinAmount</c>: an if-bet leg's own amounts.</item>
    /// </list>
    /// Every step is guarded, so the migration also completes on a database where
    /// <c>database/migrations/betting-service/003_AddTeaserAndIfBetTerms.sql</c> ran first.
    /// </summary>
    public partial class AddTeaserAndIfBetTerms : Migration
    {
        public const string Id = "20261206170838_AddTeaserAndIfBetTerms";

        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF COL_LENGTH(N'dbo.Wagers', N'ContinueOnPush') IS NULL
                    ALTER TABLE [dbo].[Wagers] ADD [ContinueOnPush] bit NOT NULL
                        CONSTRAINT [DF_Wagers_ContinueOnPush] DEFAULT CAST(0 AS bit);
                IF COL_LENGTH(N'dbo.Wagers', N'TeaserTerms') IS NULL
                    ALTER TABLE [dbo].[Wagers] ADD [TeaserTerms] nvarchar(max) NULL;
                IF COL_LENGTH(N'dbo.WagerItems', N'LegNumber') IS NULL
                    ALTER TABLE [dbo].[WagerItems] ADD [LegNumber] int NOT NULL
                        CONSTRAINT [DF_WagerItems_LegNumber] DEFAULT 0;
                IF COL_LENGTH(N'dbo.WagerItems', N'RiskAmount') IS NULL
                    ALTER TABLE [dbo].[WagerItems] ADD [RiskAmount] decimal(18,2) NULL;
                IF COL_LENGTH(N'dbo.WagerItems', N'WinAmount') IS NULL
                    ALTER TABLE [dbo].[WagerItems] ADD [WinAmount] decimal(18,2) NULL;
                """);

            // Dynamic SQL: in the idempotent deploy script this shares a batch with the ALTERs above,
            // and SQL Server compiles a batch before running it.
            migrationBuilder.Sql("""
                EXEC(N'
                WITH numbered AS (
                    SELECT [LegNumber], ROW_NUMBER() OVER (PARTITION BY [WagerId] ORDER BY [Id]) AS [Position]
                    FROM [dbo].[WagerItems])
                UPDATE numbered SET [LegNumber] = [Position] WHERE [LegNumber] = 0;
                ');
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE [dbo].[Wagers] DROP CONSTRAINT IF EXISTS [DF_Wagers_ContinueOnPush];
                ALTER TABLE [dbo].[WagerItems] DROP CONSTRAINT IF EXISTS [DF_WagerItems_LegNumber];
                ALTER TABLE [dbo].[Wagers] DROP COLUMN IF EXISTS [ContinueOnPush], COLUMN IF EXISTS [TeaserTerms];
                ALTER TABLE [dbo].[WagerItems] DROP COLUMN IF EXISTS [LegNumber], COLUMN IF EXISTS [RiskAmount], COLUMN IF EXISTS [WinAmount];
                """);
        }
    }
}
