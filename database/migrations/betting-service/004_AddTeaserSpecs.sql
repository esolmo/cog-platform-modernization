-- =============================================================================
-- betting-service: the teasers customers can be offered
-- Same change as the EF migration 20261206183926_AddTeaserSpecs.
--
--   TeaserSpecs        name, tie rule (0 push, 1 win, 2 loss), legs taken (MinPicks–MaxPicks),
--                      suspended (legacy TeaserSpecs)
--   TeaserSportRules   points a sport's spread (ItemType 1) or total (3) legs are teased by;
--                      no rule: that sport and market cannot be teased (legacy TeaserSportSpecs)
--   TeaserPayCards     price (American odds) by legs picked and legs won (legacy TeaserPayCard)
--
-- Placing a teaser copies its tie rule and the pay card for the legs picked into
-- Wagers.TeaserTerms (003), so later changes here never reprice a wager.
--
-- Run order: 004, after 003. Idempotent.
-- =============================================================================
SET NOCOUNT ON;
SET XACT_ABORT ON;
GO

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
    PRINT 'Created TeaserSpecs';
END;
GO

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
    PRINT 'Created TeaserSportRules';
END;
GO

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
    PRINT 'Created TeaserPayCards';
END;
GO
