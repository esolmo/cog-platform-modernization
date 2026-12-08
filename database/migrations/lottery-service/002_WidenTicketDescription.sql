-- =============================================================================
-- lottery-service: LotteryTickets.Description becomes nvarchar(4000)
-- Generated with `dotnet ef migrations script 20260716181336_InitialCreate 20260716221027_WidenTicketDescription --idempotent`.
-- Run order: 002. Idempotent. Run with sqlcmd -b -I.
-- =============================================================================
BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260716221027_WidenTicketDescription'
)
BEGIN
    DECLARE @var nvarchar(max);
    SELECT @var = QUOTENAME([d].[name])
    FROM [sys].[default_constraints] [d]
    INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
    WHERE ([d].[parent_object_id] = OBJECT_ID(N'[LotteryTickets]') AND [c].[name] = N'Description');
    IF @var IS NOT NULL EXEC(N'ALTER TABLE [LotteryTickets] DROP CONSTRAINT ' + @var + ';');
    ALTER TABLE [LotteryTickets] ALTER COLUMN [Description] nvarchar(4000) NOT NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260716221027_WidenTicketDescription'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20260716221027_WidenTicketDescription', N'10.0.15');
END;

COMMIT;
GO

