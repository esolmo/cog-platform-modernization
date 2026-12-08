-- =============================================================================
-- betting-service: the teasers offered: points by sport and pay card
-- Generated with `dotnet ef migrations script 20261206170838_AddTeaserAndIfBetTerms 20261206183926_AddTeaserSpecs --idempotent`.
-- Run order: 006. Idempotent. Run with sqlcmd -b -I.
-- =============================================================================
BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261206183926_AddTeaserSpecs'
)
BEGIN
    IF OBJECT_ID(N'dbo.TeaserSpecs', N'U') IS NULL
    BEGIN
        CREATE TABLE [dbo].[TeaserSpecs] (
            [Id]          int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_TeaserSpecs] PRIMARY KEY,
            [Name]        nvarchar(50)  NOT NULL,
            [Description] nvarchar(255) NULL,
            [Ties]        int NOT NULL,
            [MinPicks]    int NOT NULL,
            [MaxPicks]    int NOT NULL,
            [IsSuspended] bit NOT NULL,
            [CreatedAt]   datetime2 NOT NULL);
        CREATE UNIQUE INDEX [IX_TeaserSpecs_Name] ON [dbo].[TeaserSpecs] ([Name]);
    END;

    IF OBJECT_ID(N'dbo.TeaserSportRules', N'U') IS NULL
    BEGIN
        CREATE TABLE [dbo].[TeaserSportRules] (
            [Id]           int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_TeaserSportRules] PRIMARY KEY,
            [TeaserSpecId] int NOT NULL
                CONSTRAINT [FK_TeaserSportRules_TeaserSpecs_TeaserSpecId]
                REFERENCES [dbo].[TeaserSpecs] ([Id]) ON DELETE CASCADE,
            [SportTypeId]  int NOT NULL
                CONSTRAINT [FK_TeaserSportRules_SportTypes_SportTypeId]
                REFERENCES [dbo].[SportTypes] ([Id]),
            [ItemType]     int NOT NULL,
            [Points]       decimal(5,1) NOT NULL);
        CREATE INDEX [IX_TeaserSportRules_SportTypeId] ON [dbo].[TeaserSportRules] ([SportTypeId]);
        CREATE UNIQUE INDEX [IX_TeaserSportRules_TeaserSpecId_SportTypeId_ItemType]
            ON [dbo].[TeaserSportRules] ([TeaserSpecId], [SportTypeId], [ItemType]);
    END;

    IF OBJECT_ID(N'dbo.TeaserPayCards', N'U') IS NULL
    BEGIN
        CREATE TABLE [dbo].[TeaserPayCards] (
            [Id]           int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_TeaserPayCards] PRIMARY KEY,
            [TeaserSpecId] int NOT NULL
                CONSTRAINT [FK_TeaserPayCards_TeaserSpecs_TeaserSpecId]
                REFERENCES [dbo].[TeaserSpecs] ([Id]) ON DELETE CASCADE,
            [LegsPicked]   int NOT NULL,
            [LegsWon]      int NOT NULL,
            [Price]        decimal(8,2) NOT NULL);
        CREATE UNIQUE INDEX [IX_TeaserPayCards_TeaserSpecId_LegsPicked_LegsWon]
            ON [dbo].[TeaserPayCards] ([TeaserSpecId], [LegsPicked], [LegsWon]);
    END;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261206183926_AddTeaserSpecs'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261206183926_AddTeaserSpecs', N'10.0.15');
END;

COMMIT;
GO

