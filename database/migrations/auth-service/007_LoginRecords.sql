-- =============================================================================
-- auth-service: LoginRecords, one row per successful sign-in and its IP address (for the agents' IP Checker)
-- Generated with `dotnet ef migrations script 20261206090000_StaffRoles 20261209231543_LoginRecords --idempotent`.
-- Run order: 007. Idempotent. Run with sqlcmd -b -I.
-- =============================================================================
BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261209231543_LoginRecords'
)
BEGIN
    CREATE TABLE [LoginRecords] (
        [Id] bigint NOT NULL IDENTITY,
        [UserId] int NOT NULL,
        [UserType] int NOT NULL,
        [DomainEntityId] int NULL,
        [IpAddress] nvarchar(64) NOT NULL,
        [LoggedInAt] datetime2 NOT NULL,
        CONSTRAINT [PK_LoginRecords] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_LoginRecords_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261209231543_LoginRecords'
)
BEGIN
    CREATE INDEX [IX_LoginRecords_UserId] ON [LoginRecords] ([UserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261209231543_LoginRecords'
)
BEGIN
    CREATE INDEX [IX_LoginRecords_UserType_DomainEntityId_LoggedInAt] ON [LoginRecords] ([UserType], [DomainEntityId], [LoggedInAt]) INCLUDE ([IpAddress]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261209231543_LoginRecords'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261209231543_LoginRecords', N'10.0.15');
END;

COMMIT;
GO

