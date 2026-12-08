-- =============================================================================
-- betting-service: teasers per customer, and the base offering
-- Generated with `dotnet ef migrations script 20261206183926_AddTeaserSpecs 20261206230721_AddCustomerTeasers --idempotent`.
-- Run order: 007. Idempotent. Run with sqlcmd -b -I.
-- =============================================================================
BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261206230721_AddCustomerTeasers'
)
BEGIN
    IF COL_LENGTH(N'dbo.TeaserSpecs', N'IsBaseOffering') IS NULL
        ALTER TABLE [dbo].[TeaserSpecs]
            ADD [IsBaseOffering] bit NOT NULL CONSTRAINT [DF_TeaserSpecs_IsBaseOffering] DEFAULT (1);

    IF OBJECT_ID(N'dbo.CustomerTeaserLists', N'U') IS NULL
        CREATE TABLE [dbo].[CustomerTeaserLists] (
            [CustomerId] int NOT NULL CONSTRAINT [PK_CustomerTeaserLists] PRIMARY KEY,
            [UpdatedAt]  datetime2 NOT NULL,
            [UpdatedBy]  nvarchar(100) NOT NULL);

    IF OBJECT_ID(N'dbo.CustomerTeasers', N'U') IS NULL
    BEGIN
        CREATE TABLE [dbo].[CustomerTeasers] (
            [CustomerId]   int NOT NULL
                CONSTRAINT [FK_CustomerTeasers_CustomerTeaserLists_CustomerId]
                REFERENCES [dbo].[CustomerTeaserLists] ([CustomerId]) ON DELETE CASCADE,
            [TeaserSpecId] int NOT NULL
                CONSTRAINT [FK_CustomerTeasers_TeaserSpecs_TeaserSpecId]
                REFERENCES [dbo].[TeaserSpecs] ([Id]),
            CONSTRAINT [PK_CustomerTeasers] PRIMARY KEY ([CustomerId], [TeaserSpecId]));
        CREATE INDEX [IX_CustomerTeasers_TeaserSpecId] ON [dbo].[CustomerTeasers] ([TeaserSpecId]);
    END;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261206230721_AddCustomerTeasers'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261206230721_AddCustomerTeasers', N'10.0.15');
END;

COMMIT;
GO

