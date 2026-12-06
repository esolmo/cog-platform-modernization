using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AuthService.Migrations
{
    /// <summary>
    /// Finding #20, phase 4b: the staff roles that only admin-service had (owner's decision:
    /// create them in auth-service). Written by hand: it only inserts rows, the model is unchanged.
    /// <list type="bullet">
    /// <item>A role is inserted only if no role has that name yet (an administrator or the
    /// reconciliation script may have created it); an existing role keeps its permissions.</item>
    /// <item>They are not system roles: no code refers to them, so administrators may edit,
    /// deactivate or delete them.</item>
    /// <item>Permissions are auth-service's names, translated from admin-service's vocabulary
    /// (see <see cref="Roles"/>).</item>
    /// </list>
    /// </summary>
    public partial class StaffRoles : Migration
    {
        public const string Id = "20261206090000_StaffRoles";

        /// <summary>Marks the rows this migration inserted, so Down removes only those.</summary>
        public const string CreatedBy = "migration:StaffRoles";

        /// <summary>Role, description, permissions.</summary>
        public static readonly (string Name, string Description, string[] Permissions)[] Roles =
        [
            ("SuperAdmin", "Full system access: every permission",
                ["Wagers.Create", "Wagers.Read", "Wagers.Cancel", "Wagers.Grade",
                 "Lines.Read", "Lines.Write", "Lines.Shade",
                 "Accounts.Read", "Accounts.Write", "Accounts.Deposit", "Accounts.Withdraw",
                 "Agents.Read", "Agents.Manage", "Reports.View", "Reports.Export",
                 "Users.Manage", "Roles.Manage", "System.Config", "Lottery.Manage", "Lottery.Play"]),
            ("Supervisor", "Supervisory access: views everything, edits nothing",
                ["Wagers.Read", "Lines.Read", "Accounts.Read", "Agents.Read", "Reports.View", "Reports.Export"]),
            ("TicketWriter", "Wager entry: creates wagers and views accounts",
                ["Wagers.Create", "Wagers.Read", "Lines.Read", "Accounts.Read"]),
            ("AgentManager", "Manages customer accounts, transactions and the agent hierarchy",
                ["Accounts.Read", "Accounts.Write", "Accounts.Deposit", "Accounts.Withdraw",
                 "Agents.Read", "Agents.Manage", "Wagers.Read"]),
            ("Cashier", "Processes deposits and withdrawals",
                ["Accounts.Read", "Accounts.Deposit", "Accounts.Withdraw"]),
            ("LinesMaker", "Manages betting lines and odds",
                ["Lines.Read", "Lines.Write", "Lines.Shade", "Wagers.Read"]),
            ("ReadOnly", "View-only access",
                ["Wagers.Read", "Lines.Read", "Accounts.Read", "Agents.Read", "Reports.View"]),
        ];

        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var (name, description, permissions) in Roles)
            {
                var permissionList = string.Join(", ", permissions.Select(p => $"N'{p}'"));
                migrationBuilder.Sql($"""
                    IF NOT EXISTS (SELECT 1 FROM [Roles] WHERE [Name] = N'{name}')
                    BEGIN
                        INSERT INTO [Roles] ([Name], [Description], [IsActive], [IsSystemRole], [CreatedAt], [CreatedBy])
                        VALUES (N'{name}', N'{description}', 1, 0, SYSUTCDATETIME(), N'{CreatedBy}');

                        INSERT INTO [RolePermissions] ([RoleId], [PermissionId])
                        SELECT r.[Id], p.[Id]
                        FROM [Roles] r JOIN [Permissions] p ON p.[Name] IN ({permissionList})
                        WHERE r.[Name] = N'{name}';
                    END
                    """);
            }
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Removing a role someone holds would silently take their permissions away.
            migrationBuilder.Sql($"""
                IF EXISTS (SELECT 1 FROM [UserRoles] ur JOIN [Roles] r ON r.[Id] = ur.[RoleId]
                           WHERE r.[CreatedBy] = N'{CreatedBy}')
                    THROW 50030, 'StaffRoles: users still hold these roles; reassign them before rolling back.', 1;

                DELETE FROM [Roles] WHERE [CreatedBy] = N'{CreatedBy}';
                """);
        }
    }
}
