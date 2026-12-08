-- =============================================================================
-- auth-service: the staff roles that only admin-service had (inserted only if no role has the name)
-- Generated with `dotnet ef migrations script 20261205045554_UserProfileAndSystemRoles 20261206090000_StaffRoles --idempotent`.
-- Run order: 006. Idempotent. Run with sqlcmd -b -I.
-- =============================================================================
BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261206090000_StaffRoles'
)
BEGIN
    IF NOT EXISTS (SELECT 1 FROM [Roles] WHERE [Name] = N'SuperAdmin')
    BEGIN
        INSERT INTO [Roles] ([Name], [Description], [IsActive], [IsSystemRole], [CreatedAt], [CreatedBy])
        VALUES (N'SuperAdmin', N'Full system access: every permission', 1, 0, SYSUTCDATETIME(), N'migration:StaffRoles');

        INSERT INTO [RolePermissions] ([RoleId], [PermissionId])
        SELECT r.[Id], p.[Id]
        FROM [Roles] r JOIN [Permissions] p ON p.[Name] IN (N'Wagers.Create', N'Wagers.Read', N'Wagers.Cancel', N'Wagers.Grade', N'Lines.Read', N'Lines.Write', N'Lines.Shade', N'Accounts.Read', N'Accounts.Write', N'Accounts.Deposit', N'Accounts.Withdraw', N'Agents.Read', N'Agents.Manage', N'Reports.View', N'Reports.Export', N'Users.Manage', N'Roles.Manage', N'System.Config', N'Lottery.Manage', N'Lottery.Play')
        WHERE r.[Name] = N'SuperAdmin';
    END
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261206090000_StaffRoles'
)
BEGIN
    IF NOT EXISTS (SELECT 1 FROM [Roles] WHERE [Name] = N'Supervisor')
    BEGIN
        INSERT INTO [Roles] ([Name], [Description], [IsActive], [IsSystemRole], [CreatedAt], [CreatedBy])
        VALUES (N'Supervisor', N'Supervisory access: views everything, edits nothing', 1, 0, SYSUTCDATETIME(), N'migration:StaffRoles');

        INSERT INTO [RolePermissions] ([RoleId], [PermissionId])
        SELECT r.[Id], p.[Id]
        FROM [Roles] r JOIN [Permissions] p ON p.[Name] IN (N'Wagers.Read', N'Lines.Read', N'Accounts.Read', N'Agents.Read', N'Reports.View', N'Reports.Export')
        WHERE r.[Name] = N'Supervisor';
    END
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261206090000_StaffRoles'
)
BEGIN
    IF NOT EXISTS (SELECT 1 FROM [Roles] WHERE [Name] = N'TicketWriter')
    BEGIN
        INSERT INTO [Roles] ([Name], [Description], [IsActive], [IsSystemRole], [CreatedAt], [CreatedBy])
        VALUES (N'TicketWriter', N'Wager entry: creates wagers and views accounts', 1, 0, SYSUTCDATETIME(), N'migration:StaffRoles');

        INSERT INTO [RolePermissions] ([RoleId], [PermissionId])
        SELECT r.[Id], p.[Id]
        FROM [Roles] r JOIN [Permissions] p ON p.[Name] IN (N'Wagers.Create', N'Wagers.Read', N'Lines.Read', N'Accounts.Read')
        WHERE r.[Name] = N'TicketWriter';
    END
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261206090000_StaffRoles'
)
BEGIN
    IF NOT EXISTS (SELECT 1 FROM [Roles] WHERE [Name] = N'AgentManager')
    BEGIN
        INSERT INTO [Roles] ([Name], [Description], [IsActive], [IsSystemRole], [CreatedAt], [CreatedBy])
        VALUES (N'AgentManager', N'Manages customer accounts, transactions and the agent hierarchy', 1, 0, SYSUTCDATETIME(), N'migration:StaffRoles');

        INSERT INTO [RolePermissions] ([RoleId], [PermissionId])
        SELECT r.[Id], p.[Id]
        FROM [Roles] r JOIN [Permissions] p ON p.[Name] IN (N'Accounts.Read', N'Accounts.Write', N'Accounts.Deposit', N'Accounts.Withdraw', N'Agents.Read', N'Agents.Manage', N'Wagers.Read')
        WHERE r.[Name] = N'AgentManager';
    END
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261206090000_StaffRoles'
)
BEGIN
    IF NOT EXISTS (SELECT 1 FROM [Roles] WHERE [Name] = N'Cashier')
    BEGIN
        INSERT INTO [Roles] ([Name], [Description], [IsActive], [IsSystemRole], [CreatedAt], [CreatedBy])
        VALUES (N'Cashier', N'Processes deposits and withdrawals', 1, 0, SYSUTCDATETIME(), N'migration:StaffRoles');

        INSERT INTO [RolePermissions] ([RoleId], [PermissionId])
        SELECT r.[Id], p.[Id]
        FROM [Roles] r JOIN [Permissions] p ON p.[Name] IN (N'Accounts.Read', N'Accounts.Deposit', N'Accounts.Withdraw')
        WHERE r.[Name] = N'Cashier';
    END
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261206090000_StaffRoles'
)
BEGIN
    IF NOT EXISTS (SELECT 1 FROM [Roles] WHERE [Name] = N'LinesMaker')
    BEGIN
        INSERT INTO [Roles] ([Name], [Description], [IsActive], [IsSystemRole], [CreatedAt], [CreatedBy])
        VALUES (N'LinesMaker', N'Manages betting lines and odds', 1, 0, SYSUTCDATETIME(), N'migration:StaffRoles');

        INSERT INTO [RolePermissions] ([RoleId], [PermissionId])
        SELECT r.[Id], p.[Id]
        FROM [Roles] r JOIN [Permissions] p ON p.[Name] IN (N'Lines.Read', N'Lines.Write', N'Lines.Shade', N'Wagers.Read')
        WHERE r.[Name] = N'LinesMaker';
    END
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261206090000_StaffRoles'
)
BEGIN
    IF NOT EXISTS (SELECT 1 FROM [Roles] WHERE [Name] = N'ReadOnly')
    BEGIN
        INSERT INTO [Roles] ([Name], [Description], [IsActive], [IsSystemRole], [CreatedAt], [CreatedBy])
        VALUES (N'ReadOnly', N'View-only access', 1, 0, SYSUTCDATETIME(), N'migration:StaffRoles');

        INSERT INTO [RolePermissions] ([RoleId], [PermissionId])
        SELECT r.[Id], p.[Id]
        FROM [Roles] r JOIN [Permissions] p ON p.[Name] IN (N'Wagers.Read', N'Lines.Read', N'Accounts.Read', N'Agents.Read', N'Reports.View')
        WHERE r.[Name] = N'ReadOnly';
    END
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261206090000_StaffRoles'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261206090000_StaffRoles', N'10.0.15');
END;

COMMIT;
GO

