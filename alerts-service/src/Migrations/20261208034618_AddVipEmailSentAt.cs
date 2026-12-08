using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AlertsService.Migrations
{
    /// <inheritdoc />
    public partial class AddVipEmailSentAt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "VipEmailSentAt",
                table: "AlertTickets",
                type: "datetime2",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "VipEmailSentAt",
                table: "AlertTickets");
        }
    }
}
