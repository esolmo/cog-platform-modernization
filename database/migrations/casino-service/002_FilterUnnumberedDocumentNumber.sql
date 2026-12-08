-- =============================================================================
-- casino-service: the unique index on CasinoTransactions.DocumentNumber ignores 0
-- A transfer is saved with DocumentNumber 0 and numbered (its id) in a second save,
-- so two transfers starting together used to collide on the index. Also drops the
-- leftover default on CasinoPlayers.CasinoId (the service always writes it).
-- Generated with `dotnet ef migrations script 20260414000000_InitialCreate
-- 20261208041848_FilterUnnumberedDocumentNumber --idempotent`; records itself in
-- __EFMigrationsHistory.
-- Run order: 002, after 001. Idempotent. Run with sqlcmd -b -I (the filtered index
-- needs QUOTED_IDENTIFIER on).
-- =============================================================================
BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261208041848_FilterUnnumberedDocumentNumber'
)
BEGIN
    DROP INDEX [IX_CasinoTransactions_DocumentNumber] ON [CasinoTransactions];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261208041848_FilterUnnumberedDocumentNumber'
)
BEGIN
    DECLARE @var nvarchar(max);
    SELECT @var = QUOTENAME([d].[name])
    FROM [sys].[default_constraints] [d]
    INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
    WHERE ([d].[parent_object_id] = OBJECT_ID(N'[CasinoPlayers]') AND [c].[name] = N'CasinoId');
    IF @var IS NOT NULL EXEC(N'ALTER TABLE [CasinoPlayers] DROP CONSTRAINT ' + @var + ';');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261208041848_FilterUnnumberedDocumentNumber'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [IX_CasinoTransactions_DocumentNumber] ON [CasinoTransactions] ([DocumentNumber]) WHERE [DocumentNumber] <> 0');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261208041848_FilterUnnumberedDocumentNumber'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261208041848_FilterUnnumberedDocumentNumber', N'10.0.15');
END;

COMMIT;
GO

