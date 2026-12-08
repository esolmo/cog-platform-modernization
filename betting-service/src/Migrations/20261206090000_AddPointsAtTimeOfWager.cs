using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BettingService.Migrations
{
    /// <summary>
    /// Records the points (the home team's spread, or the total) a spread or total leg was
    /// accepted at, in <c>WagerItems.PointsAtTimeOfWager</c>. Grading used the game's line at
    /// grading time, so a line that moved after the wager graded it at the wrong number (and a
    /// removed line at 0).
    /// <para>
    /// Pending legs placed before this migration are filled from the line as it stands when the
    /// migration runs: the closest value still known, and what grading would have used anyway.
    /// Legs whose line has no value stay NULL and are graded no action (stake returned). Graded
    /// legs are left NULL. The column is added only if missing, so the migration also completes on
    /// a database that ran <c>database/migrations/betting-service/002_AddPointsAtTimeOfWager.sql</c>.
    /// </para>
    /// </summary>
    public partial class AddPointsAtTimeOfWager : Migration
    {
        public const string Id = "20261206090000_AddPointsAtTimeOfWager";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF COL_LENGTH(N'dbo.WagerItems', N'PointsAtTimeOfWager') IS NULL
                    ALTER TABLE [dbo].[WagerItems] ADD [PointsAtTimeOfWager] decimal(6,2) NULL;
                """);

            // Dynamic SQL: in the idempotent deploy script this shares a batch with the ALTER above,
            // and SQL Server compiles a batch before running it.
            // ItemType 1 = Spread, 3 = Total; Status 1 = Pending.
            migrationBuilder.Sql("""
                EXEC(N'
                UPDATE i
                SET i.[PointsAtTimeOfWager] = CASE i.[ItemType] WHEN 1 THEN l.[Spread] WHEN 3 THEN l.[Total] END
                FROM [dbo].[WagerItems] i
                JOIN [dbo].[LineSets] l ON l.[GamePeriodId] = i.[GamePeriodId]
                WHERE i.[Status] = 1 AND i.[ItemType] IN (1, 3) AND i.[PointsAtTimeOfWager] IS NULL;
                ');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "PointsAtTimeOfWager", table: "WagerItems");
        }
    }
}
