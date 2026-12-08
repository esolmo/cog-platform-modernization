-- =============================================================================
-- alerts-service: AlertTickets.VipEmailSentAt (when the VIP e-mail for an alert was sent;
-- claimed atomically, so concurrent polls send it at most once)
-- Generated with `dotnet ef migrations script 20260409120000_InitialCreate 20261208034618_AddVipEmailSentAt --idempotent`.
-- Run order: 002. Idempotent. Run with sqlcmd -b -I.
-- =============================================================================
BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261208034618_AddVipEmailSentAt'
)
BEGIN
    ALTER TABLE [AlertTickets] ADD [VipEmailSentAt] datetime2 NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261208034618_AddVipEmailSentAt'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261208034618_AddVipEmailSentAt', N'10.0.15');
END;

COMMIT;
GO

