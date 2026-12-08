using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BettingService.Migrations
{
    /// <summary>
    /// <c>Wagers.PlacedBy</c>: the login that placed a wager (the customer, its agent or a ticket
    /// writer taking the customer's call). Guarded, so it also completes after
    /// the earlier hand-written <c>007_AddWagerPlacedBy.sql</c>. Rolling back refuses
    /// (50024) while any wager records who placed it: that audit trail would be lost.
    /// </summary>
    public partial class AddWagerPlacedBy : Migration
    {
        public const string Id = "20261207041148_AddWagerPlacedBy";

        /// <summary>The rollback's error when wagers record who placed them.</summary>
        public const int PlacedByRecordedError = 50024;

        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(AddColumnSql);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Dynamic SQL: the column is named in a batch that compiles before it is checked.
            migrationBuilder.Sql($"""
                IF COL_LENGTH(N'dbo.Wagers', N'PlacedBy') IS NOT NULL
                BEGIN
                    DECLARE @recorded bit = 0;
                    EXEC sp_executesql N'SELECT @r = CASE WHEN EXISTS (SELECT 1 FROM [dbo].[Wagers] WHERE [PlacedBy] IS NOT NULL) THEN 1 ELSE 0 END',
                        N'@r bit OUTPUT', @r = @recorded OUTPUT;
                    IF @recorded = 1
                        THROW {PlacedByRecordedError}, N'Wagers record who placed them; dropping PlacedBy would lose that audit trail. Roll forward instead.', 1;
                    ALTER TABLE [dbo].[Wagers] DROP COLUMN [PlacedBy];
                END
                """);
        }

        /// <summary>The same statement as the earlier hand-written <c>007_AddWagerPlacedBy.sql</c>, without its GO separators and messages.</summary>
        internal const string AddColumnSql = """
            IF COL_LENGTH(N'dbo.Wagers', N'PlacedBy') IS NULL
                ALTER TABLE [dbo].[Wagers] ADD [PlacedBy] nvarchar(100) NULL;
            """;
    }
}
