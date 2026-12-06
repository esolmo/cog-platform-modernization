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
    /// The backups are a one-release safety net, so the drop refuses (error 50034) while they
    /// still hold users or role assignments and were moved less than <see cref="MinimumDaysKept"/>
    /// days ago (<c>sys.tables.modify_date</c>, which <c>ALTER SCHEMA … TRANSFER</c> sets). That
    /// stops a database that skipped a release from moving and dropping them in one update; it
    /// then stays at <see cref="RetireUserAndRoleTables"/> until the next deployment. A new
    /// database, whose backups hold only the seeded roles and permissions, is not held back. To
    /// drop early on purpose, create the marker table <see cref="EarlyDropMarker"/> in the schema
    /// and migrate again.
    /// </para>
    /// <para>
    /// There is no undo: <see cref="Down"/> changes nothing, and rolling back further is refused by
    /// <see cref="RetireUserAndRoleTables"/> (error 50031). Take a database backup first.
    /// </para>
    /// </summary>
    public partial class DropAdminBackupTables : Migration
    {
        public const string Id = "20261208090000_DropAdminBackupTables";

        /// <summary>The error the drop refuses with while the backups are kept.</summary>
        public const int KeptForOneReleaseError = 50034;

        /// <summary>How long the backups are kept after the move: one release.</summary>
        public const int MinimumDaysKept = 7;

        /// <summary>A table in the backup schema that lets the drop run before <see cref="MinimumDaysKept"/>.</summary>
        public const string EarlyDropMarker = "ConfirmEarlyDrop";

        /// <summary>The backups that hold data nobody can recreate (the roles and permissions are seeded).</summary>
        private static readonly string[] UserDataTables = ["ApplicationUsers", "UserRoles", "RolePermissions"];

        protected override void Up(MigrationBuilder migrationBuilder)
        {
            const string schema = RetireUserAndRoleTables.BackupSchema;

            migrationBuilder.Sql($"""
                IF OBJECT_ID(N'[{schema}].[{EarlyDropMarker}]', N'U') IS NULL
                   AND EXISTS (SELECT 1 FROM sys.tables t
                               JOIN sys.partitions p ON p.object_id = t.object_id AND p.index_id IN (0, 1)
                               WHERE t.schema_id = SCHEMA_ID(N'{schema}') AND t.name IN ({Quoted(UserDataTables)})
                                 AND p.rows > 0)
                   AND EXISTS (SELECT 1 FROM sys.tables
                               WHERE schema_id = SCHEMA_ID(N'{schema}') AND name IN ({TableNames})
                                 AND modify_date > DATEADD(day, -{MinimumDaysKept}, GETDATE()))
                    THROW {KeptForOneReleaseError}, 'The {schema} tables still hold users and were moved less than {MinimumDaysKept} days ago: they are kept for one release. Apply DropAdminBackupTables in the next release, or, to drop them now, run CREATE TABLE {schema}.{EarlyDropMarker} (Id int) and apply the migrations again.', 1;
                """);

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
            migrationBuilder.Sql($"DROP TABLE IF EXISTS [{schema}].[{EarlyDropMarker}];");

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

        private static string TableNames => Quoted(RetireUserAndRoleTables.Tables);

        private static string Quoted(IEnumerable<string> names) => string.Join(", ", names.Select(n => $"N'{n}'"));
    }
}
