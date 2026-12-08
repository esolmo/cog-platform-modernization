using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BettingService.Migrations
{
    /// <summary>
    /// The teasers customers can be offered (legacy <c>TeaserSpecs</c>, <c>TeaserSportSpecs</c>,
    /// <c>TeaserPayCard</c>): <c>TeaserSpecs</c>, <c>TeaserSportRules</c> (points by sport and
    /// market) and <c>TeaserPayCards</c> (price by legs picked and won). Every step is guarded, so
    /// the migration also completes on a database where
    /// the earlier hand-written <c>004_AddTeaserSpecs.sql</c> ran first.
    /// </summary>
    public partial class AddTeaserSpecs : Migration
    {
        public const string Id = "20261206183926_AddTeaserSpecs";

        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(CreateTablesSql);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TABLE IF EXISTS [dbo].[TeaserPayCards];
                DROP TABLE IF EXISTS [dbo].[TeaserSportRules];
                DROP TABLE IF EXISTS [dbo].[TeaserSpecs];
                """);
        }

        /// <summary>The same statements as the earlier hand-written <c>004_AddTeaserSpecs.sql</c>, without its GO separators and messages.</summary>
        internal const string CreateTablesSql = """
            IF OBJECT_ID(N'dbo.TeaserSpecs', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[TeaserSpecs] (
                    [Id]          int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_TeaserSpecs] PRIMARY KEY,
                    [Name]        nvarchar(50)  NOT NULL,
                    [Description] nvarchar(255) NULL,
                    [Ties]        int NOT NULL,
                    [MinPicks]    int NOT NULL,
                    [MaxPicks]    int NOT NULL,
                    [IsSuspended] bit NOT NULL,
                    [CreatedAt]   datetime2 NOT NULL);
                CREATE UNIQUE INDEX [IX_TeaserSpecs_Name] ON [dbo].[TeaserSpecs] ([Name]);
            END;

            IF OBJECT_ID(N'dbo.TeaserSportRules', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[TeaserSportRules] (
                    [Id]           int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_TeaserSportRules] PRIMARY KEY,
                    [TeaserSpecId] int NOT NULL
                        CONSTRAINT [FK_TeaserSportRules_TeaserSpecs_TeaserSpecId]
                        REFERENCES [dbo].[TeaserSpecs] ([Id]) ON DELETE CASCADE,
                    [SportTypeId]  int NOT NULL
                        CONSTRAINT [FK_TeaserSportRules_SportTypes_SportTypeId]
                        REFERENCES [dbo].[SportTypes] ([Id]),
                    [ItemType]     int NOT NULL,
                    [Points]       decimal(5,1) NOT NULL);
                CREATE INDEX [IX_TeaserSportRules_SportTypeId] ON [dbo].[TeaserSportRules] ([SportTypeId]);
                CREATE UNIQUE INDEX [IX_TeaserSportRules_TeaserSpecId_SportTypeId_ItemType]
                    ON [dbo].[TeaserSportRules] ([TeaserSpecId], [SportTypeId], [ItemType]);
            END;

            IF OBJECT_ID(N'dbo.TeaserPayCards', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[TeaserPayCards] (
                    [Id]           int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_TeaserPayCards] PRIMARY KEY,
                    [TeaserSpecId] int NOT NULL
                        CONSTRAINT [FK_TeaserPayCards_TeaserSpecs_TeaserSpecId]
                        REFERENCES [dbo].[TeaserSpecs] ([Id]) ON DELETE CASCADE,
                    [LegsPicked]   int NOT NULL,
                    [LegsWon]      int NOT NULL,
                    [Price]        decimal(8,2) NOT NULL);
                CREATE UNIQUE INDEX [IX_TeaserPayCards_TeaserSpecId_LegsPicked_LegsWon]
                    ON [dbo].[TeaserPayCards] ([TeaserSpecId], [LegsPicked], [LegsWon]);
            END;
            """;
    }
}
