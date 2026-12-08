-- =============================================================================
-- betting-service: the login that placed each wager (customer, agent or ticket writer)
-- Generated with `dotnet ef migrations script 20261206231804_AllowUnpricedTeaserLegs 20261207041148_AddWagerPlacedBy --idempotent`.
-- Run order: 009. Idempotent. Run with sqlcmd -b -I.
-- =============================================================================
BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261207041148_AddWagerPlacedBy'
)
BEGIN
    IF COL_LENGTH(N'dbo.Wagers', N'PlacedBy') IS NULL
        ALTER TABLE [dbo].[Wagers] ADD [PlacedBy] nvarchar(100) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261207041148_AddWagerPlacedBy'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261207041148_AddWagerPlacedBy', N'10.0.15');
END;

COMMIT;
GO

