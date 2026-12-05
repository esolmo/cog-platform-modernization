using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BettingService.Migrations
{
    /// <summary>
    /// Review finding #20, phase 2: Wagers.CustomerId/AgentId and LineShades.AgentId hold
    /// accounts-service ids, so the foreign keys into betting's own Customers/Agents copies go.
    /// Wagers gains CustomerLoginName (a snapshot for display) and an (AgentId, Status) index.
    /// <para>
    /// Existing rows hold betting-service ids, which would now mean other people. There is no
    /// real betting data (decision 3, 2026-12-05), so the migration refuses to run while any
    /// wager or shade exists. In Development/Testing, <c>AccountsIdsMigrationGuard</c> clears them
    /// at startup first; anywhere else the guard stops the service instead.
    /// </para>
    /// <para>
    /// Hand-written on purpose: betting's model snapshot had drifted from the schema before this
    /// change (table names, seed data), and a generated migration would have included all of that.
    /// Only this phase's operations are here, and the snapshot was updated for them only.
    /// </para>
    /// </summary>
    public partial class AccountsServiceIds : Migration
    {
        public const string Id = "20261205120000_AccountsServiceIds";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [Wagers]) OR EXISTS (SELECT 1 FROM [LineShades])
                    THROW 50020, 'AccountsServiceIds: Wagers/LineShades hold betting-service ids. Clear them (no real data exists) or map them by login name before migrating. See docs/plans/finding-20-single-source-of-truth.md, phase 2.', 1;
                """);

            migrationBuilder.DropForeignKey(name: "FK_Wagers_Customers_CustomerId", table: "Wagers");
            migrationBuilder.DropForeignKey(name: "FK_LineShades_Agents_AgentId", table: "LineShades");

            migrationBuilder.AddColumn<string>(
                name: "CustomerLoginName",
                table: "Wagers",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateIndex(
                name: "IX_Wagers_AgentId_Status",
                table: "Wagers",
                columns: new[] { "AgentId", "Status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Rows written since Up hold accounts-service ids, which the foreign keys below would
            // reject (or, worse, accept as the wrong betting-service customer). Clear them first.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [Wagers]) OR EXISTS (SELECT 1 FROM [LineShades])
                    THROW 50021, 'AccountsServiceIds (down): Wagers/LineShades hold accounts-service ids. Clear them before rolling back.', 1;
                """);

            migrationBuilder.DropIndex(name: "IX_Wagers_AgentId_Status", table: "Wagers");
            migrationBuilder.DropColumn(name: "CustomerLoginName", table: "Wagers");

            migrationBuilder.AddForeignKey(
                name: "FK_Wagers_Customers_CustomerId",
                table: "Wagers",
                column: "CustomerId",
                principalTable: "Customers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_LineShades_Agents_AgentId",
                table: "LineShades",
                column: "AgentId",
                principalTable: "Agents",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
