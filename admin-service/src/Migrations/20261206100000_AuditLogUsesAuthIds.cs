using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AdminService.Migrations
{
    /// <summary>
    /// Finding #20, phase 4b: users live in auth-service, so <c>AuditLogs.UserId</c> holds the
    /// acting user's auth-service id and can no longer reference <c>ApplicationUsers</c>.
    /// Older rows keep their admin-service ids; <c>Username</c> says who they were.
    /// </summary>
    public partial class AuditLogUsesAuthIds : Migration
    {
        public const string Id = "20261206100000_AuditLogUsesAuthIds";

        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AuditLogs_ApplicationUsers_UserId",
                table: "AuditLogs");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // WITH NOCHECK: rows written since Up hold auth-service ids that ApplicationUsers lacks.
            migrationBuilder.Sql("""
                ALTER TABLE [AuditLogs] WITH NOCHECK
                    ADD CONSTRAINT [FK_AuditLogs_ApplicationUsers_UserId]
                    FOREIGN KEY ([UserId]) REFERENCES [ApplicationUsers] ([Id]);
                """);
        }
    }
}
