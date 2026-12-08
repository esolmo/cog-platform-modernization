using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BettingService.Migrations
{
    /// <summary>
    /// Teasers per customer (legacy <c>CustTeaser</c> and <c>TeaserSpecs.BaseOfferingFlag</c>):
    /// <c>TeaserSpecs.IsBaseOffering</c> (default 1, so every existing teaser stays offered to
    /// everyone), <c>CustomerTeaserLists</c> (a customer with its own list) and
    /// <c>CustomerTeasers</c> (the teasers on it). Every step is guarded, so the migration also
    /// completes on a database where the earlier hand-written <c>005_AddCustomerTeasers.sql</c> ran first.
    /// </summary>
    public partial class AddCustomerTeasers : Migration
    {
        public const string Id = "20261206230721_AddCustomerTeasers";

        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(CreateTablesSql);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TABLE IF EXISTS [dbo].[CustomerTeasers];
                DROP TABLE IF EXISTS [dbo].[CustomerTeaserLists];

                DECLARE @defaultConstraint sysname = (
                    SELECT dc.name FROM sys.default_constraints dc
                    JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id
                    WHERE dc.parent_object_id = OBJECT_ID(N'dbo.TeaserSpecs') AND c.name = N'IsBaseOffering');
                IF @defaultConstraint IS NOT NULL
                BEGIN
                    DECLARE @dropDefault nvarchar(400) = N'ALTER TABLE [dbo].[TeaserSpecs] DROP CONSTRAINT ' + QUOTENAME(@defaultConstraint);
                    EXEC sp_executesql @dropDefault;
                END;
                IF COL_LENGTH(N'dbo.TeaserSpecs', N'IsBaseOffering') IS NOT NULL
                    ALTER TABLE [dbo].[TeaserSpecs] DROP COLUMN [IsBaseOffering];
                """);
        }

        /// <summary>The same statements as the earlier hand-written <c>005_AddCustomerTeasers.sql</c>, without its GO separators and messages.</summary>
        internal const string CreateTablesSql = """
            IF COL_LENGTH(N'dbo.TeaserSpecs', N'IsBaseOffering') IS NULL
                ALTER TABLE [dbo].[TeaserSpecs]
                    ADD [IsBaseOffering] bit NOT NULL CONSTRAINT [DF_TeaserSpecs_IsBaseOffering] DEFAULT (1);

            IF OBJECT_ID(N'dbo.CustomerTeaserLists', N'U') IS NULL
                CREATE TABLE [dbo].[CustomerTeaserLists] (
                    [CustomerId] int NOT NULL CONSTRAINT [PK_CustomerTeaserLists] PRIMARY KEY,
                    [UpdatedAt]  datetime2 NOT NULL,
                    [UpdatedBy]  nvarchar(100) NOT NULL);

            IF OBJECT_ID(N'dbo.CustomerTeasers', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[CustomerTeasers] (
                    [CustomerId]   int NOT NULL
                        CONSTRAINT [FK_CustomerTeasers_CustomerTeaserLists_CustomerId]
                        REFERENCES [dbo].[CustomerTeaserLists] ([CustomerId]) ON DELETE CASCADE,
                    [TeaserSpecId] int NOT NULL
                        CONSTRAINT [FK_CustomerTeasers_TeaserSpecs_TeaserSpecId]
                        REFERENCES [dbo].[TeaserSpecs] ([Id]),
                    CONSTRAINT [PK_CustomerTeasers] PRIMARY KEY ([CustomerId], [TeaserSpecId]));
                CREATE INDEX [IX_CustomerTeasers_TeaserSpecId] ON [dbo].[CustomerTeasers] ([TeaserSpecId]);
            END;
            """;
    }
}
