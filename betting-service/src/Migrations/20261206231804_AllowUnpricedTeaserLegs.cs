using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BettingService.Migrations
{
    /// <summary>
    /// <c>WagerItems.LineAtTimeOfWager</c> becomes nullable: a teaser leg on a spread or total with
    /// no posted price is accepted without one, because a teaser pays from its pay card. Guarded,
    /// so it also completes after the earlier hand-written <c>006_AllowUnpricedTeaserLegs.sql</c>.
    /// Rolling back refuses (50023) while any leg has no price: there is no price to give it.
    /// </summary>
    public partial class AllowUnpricedTeaserLegs : Migration
    {
        public const string Id = "20261206231804_AllowUnpricedTeaserLegs";

        /// <summary>The rollback's error when unpriced legs exist.</summary>
        public const int UnpricedLegsError = 50023;

        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(AllowNullSql);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql($"""
                IF EXISTS (SELECT 1 FROM [dbo].[WagerItems] WHERE [LineAtTimeOfWager] IS NULL)
                    THROW {UnpricedLegsError}, N'Teaser legs without a price exist; LineAtTimeOfWager cannot be made NOT NULL. Roll forward instead.', 1;
                ALTER TABLE [dbo].[WagerItems] ALTER COLUMN [LineAtTimeOfWager] decimal(8,2) NOT NULL;
                """);
        }

        /// <summary>The same statement as the earlier hand-written <c>006_AllowUnpricedTeaserLegs.sql</c>, without its GO separators and messages.</summary>
        internal const string AllowNullSql = """
            IF EXISTS (SELECT 1 FROM sys.columns
                       WHERE object_id = OBJECT_ID(N'dbo.WagerItems') AND name = N'LineAtTimeOfWager' AND is_nullable = 0)
                ALTER TABLE [dbo].[WagerItems] ALTER COLUMN [LineAtTimeOfWager] decimal(8,2) NULL;
            """;
    }
}
