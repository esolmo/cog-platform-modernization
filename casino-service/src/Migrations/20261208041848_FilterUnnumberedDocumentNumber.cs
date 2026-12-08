using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CasinoService.Migrations
{
    /// <inheritdoc />
    public partial class FilterUnnumberedDocumentNumber : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_CasinoTransactions_DocumentNumber",
                table: "CasinoTransactions");

            migrationBuilder.AlterColumn<int>(
                name: "CasinoId",
                table: "CasinoPlayers",
                type: "int",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "int",
                oldDefaultValue: 2);

            migrationBuilder.CreateIndex(
                name: "IX_CasinoTransactions_DocumentNumber",
                table: "CasinoTransactions",
                column: "DocumentNumber",
                unique: true,
                filter: "[DocumentNumber] <> 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_CasinoTransactions_DocumentNumber",
                table: "CasinoTransactions");

            migrationBuilder.AlterColumn<int>(
                name: "CasinoId",
                table: "CasinoPlayers",
                type: "int",
                nullable: false,
                defaultValue: 2,
                oldClrType: typeof(int),
                oldType: "int");

            migrationBuilder.CreateIndex(
                name: "IX_CasinoTransactions_DocumentNumber",
                table: "CasinoTransactions",
                column: "DocumentNumber",
                unique: true);
        }
    }
}
