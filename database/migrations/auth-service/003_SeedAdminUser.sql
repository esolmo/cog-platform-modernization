-- =============================================================================
-- auth-service: the `admin` login (password Admin123!) with the Admin role.
-- CHANGE ITS PASSWORD OR DEACTIVATE IT right after a deployment outside development.
-- Generated with `dotnet ef migrations script 20260410165228_SyncModel 20260410180000_SeedAdminUser --idempotent`.
-- Run order: 003. Idempotent. Run with sqlcmd -b -I.
-- =============================================================================
BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260410180000_SeedAdminUser'
)
BEGIN

                    IF NOT EXISTS (SELECT 1 FROM Users WHERE LoginName = 'admin')
                    BEGIN
                        INSERT INTO Users (LoginName, PasswordHash, Email, IsActive, MaxLevel, UserType, CreatedBy, CreatedAt)
                        VALUES ('admin', '$2a$11$5dqVr/jVOb7JyZ2On5p8nOaFgifVbN9xqfYdmq3TRAYwX15WzdIQK', 'admin@cog.local', 1, 'Admin', 3, 'seed', '2024-01-01T00:00:00Z');
                        -- UserType 3 = Employee
                    END
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260410180000_SeedAdminUser'
)
BEGIN

                    IF NOT EXISTS (
                        SELECT 1 FROM UserRoles ur
                        INNER JOIN Users u ON ur.UserId = u.Id
                        WHERE u.LoginName = 'admin' AND ur.RoleId = 5
                    )
                    BEGIN
                        INSERT INTO UserRoles (UserId, RoleId, AssignedBy, AssignedAt)
                        SELECT Id, 5, 'seed', '2024-01-01T00:00:00Z'
                        FROM   Users
                        WHERE  LoginName = 'admin';
                    END
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260410180000_SeedAdminUser'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20260410180000_SeedAdminUser', N'10.0.15');
END;

COMMIT;
GO

