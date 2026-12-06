using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AdminService.Migrations
{
    /// <summary>
    /// Finding #20, phase 4b step 4: users, roles and permissions live in auth-service, so
    /// admin-service's copies are retired. They are moved, with their rows, keys and indexes,
    /// into the <c>admin_backup</c> schema and kept for one release; the next release drops
    /// that schema. Foreign keys from tables that stay (the SQL scripts gave
    /// <c>SystemConfigurations</c> one to <c>ApplicationUsers</c>) are dropped first, so the
    /// backups can be dropped on their own.
    /// </summary>
    public partial class RetireUserAndRoleTables : Migration
    {
        public const string Id = "20261207090000_RetireUserAndRoleTables";
        public const string BackupSchema = "admin_backup";

        /// <summary>Children first, so Down can restore them in reverse.</summary>
        public static readonly string[] Tables = ["UserRoles", "RolePermissions", "ApplicationUsers", "Roles", "Permissions"];

        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(BackupSchema);

            migrationBuilder.Sql($"""
                DECLARE @retired TABLE (object_id int PRIMARY KEY);
                INSERT INTO @retired
                SELECT object_id FROM sys.tables WHERE schema_id = SCHEMA_ID(N'dbo') AND name IN ({TableNames});

                DECLARE @drop nvarchar(max) = N'';
                SELECT @drop += N'ALTER TABLE ' + QUOTENAME(SCHEMA_NAME(t.schema_id)) + N'.' + QUOTENAME(t.name)
                              + N' DROP CONSTRAINT ' + QUOTENAME(fk.name) + N';'
                FROM sys.foreign_keys fk
                JOIN sys.tables t ON t.object_id = fk.parent_object_id
                WHERE fk.referenced_object_id IN (SELECT object_id FROM @retired)
                  AND fk.parent_object_id NOT IN (SELECT object_id FROM @retired);
                EXEC sys.sp_executesql @drop;
                """);

            foreach (var table in Tables)
                migrationBuilder.Sql($"ALTER SCHEMA [{BackupSchema}] TRANSFER [dbo].[{table}];");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql($"""
                IF OBJECT_ID(N'[{BackupSchema}].[ApplicationUsers]') IS NULL
                    THROW 50031, 'The {BackupSchema} tables are gone (dropped one release after RetireUserAndRoleTables): restore admin-service''s user and role tables from a database backup instead.', 1;
                """);

            foreach (var table in Tables.Reverse())
                migrationBuilder.Sql($"ALTER SCHEMA [dbo] TRANSFER [{BackupSchema}].[{table}];");

            migrationBuilder.Sql($"DROP SCHEMA [{BackupSchema}];");
        }

        private static string TableNames => string.Join(", ", Tables.Select(t => $"N'{t}'"));
    }
}
