-- =============================================================================
-- betting-service: a teaser leg may have no price (WagerItems.LineAtTimeOfWager becomes NULL-able)
-- Generated with `dotnet ef migrations script 20261206230721_AddCustomerTeasers 20261206231804_AllowUnpricedTeaserLegs --idempotent`.
-- Run order: 008. Idempotent. Run with sqlcmd -b -I.
-- =============================================================================
BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261206231804_AllowUnpricedTeaserLegs'
)
BEGIN
    IF EXISTS (SELECT 1 FROM sys.columns
               WHERE object_id = OBJECT_ID(N'dbo.WagerItems') AND name = N'LineAtTimeOfWager' AND is_nullable = 0)
        ALTER TABLE [dbo].[WagerItems] ALTER COLUMN [LineAtTimeOfWager] decimal(8,2) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261206231804_AllowUnpricedTeaserLegs'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261206231804_AllowUnpricedTeaserLegs', N'10.0.15');
END;

COMMIT;
GO

