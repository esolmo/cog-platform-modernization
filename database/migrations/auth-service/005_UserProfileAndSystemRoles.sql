-- =============================================================================
-- auth-service: Users.FirstName and LastName; Roles.IsSystemRole (the seeded roles are system roles)
-- Generated with `dotnet ef migrations script 20261205001911_RefreshTokenRevocationConcurrency 20261205045554_UserProfileAndSystemRoles --idempotent`.
-- Run order: 005. Idempotent. Run with sqlcmd -b -I.
-- =============================================================================
BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261205045554_UserProfileAndSystemRoles'
)
BEGIN
    ALTER TABLE [Users] ADD [FirstName] nvarchar(100) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261205045554_UserProfileAndSystemRoles'
)
BEGIN
    ALTER TABLE [Users] ADD [LastName] nvarchar(100) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261205045554_UserProfileAndSystemRoles'
)
BEGIN
    ALTER TABLE [Roles] ADD [IsSystemRole] bit NOT NULL DEFAULT CAST(0 AS bit);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261205045554_UserProfileAndSystemRoles'
)
BEGIN
    EXEC(N'UPDATE [Roles] SET [IsSystemRole] = 1 WHERE [Id] BETWEEN 1 AND 8');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261205045554_UserProfileAndSystemRoles'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261205045554_UserProfileAndSystemRoles', N'10.0.15');
END;

COMMIT;
GO

