using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AuthService.Migrations
{
    /// <summary>
    /// Used to insert the <c>admin</c> login with the published password <c>Admin123!</c> into
    /// every database. It no longer does: Development start-up creates that login, start-up
    /// elsewhere deactivates one this migration left with its published password, and a first
    /// administrator outside Development comes from configuration
    /// (see <see cref="AuthService.Data.AdminSeeding"/>). The migration stays, empty, so databases
    /// that applied it keep a matching history.
    /// </summary>
    public partial class SeedAdminUser : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
        }
    }
}
