using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AdminService.Migrations
{
    /// <summary>
    /// Finding #20, phase 4b, one release after step 4: drops the copies of admin-service's
    /// user and role tables that <see cref="RetireUserAndRoleTables"/> kept in the
    /// <c>admin_backup</c> schema, then the schema itself if nothing else is in it. Users, roles
    /// and permissions live in auth-service. Tables already gone are skipped, so the migration
    /// also completes on a database that ran
    /// <c>database/migrations/admin-service/003_DropAdminBackupTables.sql</c>.
    /// <para>
    /// There is no undo: <see cref="Down"/> changes nothing, and rolling back further is refused by
    /// <see cref="RetireUserAndRoleTables"/> (error 50031). Take a database backup first.
    /// </para>
    /// </summary>
    public partial class DropAdminBackupTables : Migration
    {
        public const string Id = "20261208090000_DropAdminBackupTables";

        protected override void Up(MigrationBuilder migrationBuilder)
        {
            const string schema = RetireUserAndRoleTables.BackupSchema;

            // Keys from any other table into the backups would block the drop.
            migrationBuilder.Sql($"""
                DECLARE @backups TABLE (object_id int PRIMARY KEY);
                INSERT INTO @backups
                SELECT object_id FROM sys.tables WHERE schema_id = SCHEMA_ID(N'{schema}') AND name IN ({TableNames});

                DECLARE @drop nvarchar(max) = N'';
                SELECT @drop += N'ALTER TABLE ' + QUOTENAME(SCHEMA_NAME(t.schema_id)) + N'.' + QUOTENAME(t.name)
                              + N' DROP CONSTRAINT ' + QUOTENAME(fk.name) + N';'
                FROM sys.foreign_keys fk
                JOIN sys.tables t ON t.object_id = fk.parent_object_id
                WHERE fk.referenced_object_id IN (SELECT object_id FROM @backups)
                  AND fk.parent_object_id NOT IN (SELECT object_id FROM @backups);
                EXEC sys.sp_executesql @drop;
                """);

            // Children first, so the keys between the backups never block a drop.
            foreach (var table in RetireUserAndRoleTables.Tables)
                migrationBuilder.Sql($"DROP TABLE IF EXISTS [{schema}].[{table}];");

            migrationBuilder.Sql($"""
                IF SCHEMA_ID(N'{schema}') IS NOT NULL
                   AND NOT EXISTS (SELECT 1 FROM sys.objects WHERE schema_id = SCHEMA_ID(N'{schema}'))
                    DROP SCHEMA [{schema}];
                """);
        }

        /// <summary>The dropped rows cannot be brought back by a migration.</summary>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
        }

        private static string TableNames =>
            string.Join(", ", RetireUserAndRoleTables.Tables.Select(t => $"N'{t}'"));
    }
}
