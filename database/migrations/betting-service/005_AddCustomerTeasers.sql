-- =============================================================================
-- betting-service: teasers per customer
-- Same change as the EF migration 20261206230721_AddCustomerTeasers.
--
--   TeaserSpecs.IsBaseOffering  offered to customers without a list of their own
--                               (legacy TeaserSpecs.BaseOfferingFlag); default 1, so
--                               every existing teaser stays offered to everyone
--   CustomerTeaserLists         a customer (accounts-service id) with its own list
--                               (legacy CustTeaser); an empty list offers no teasers
--   CustomerTeasers             the teasers on that list
--
-- A suspended teaser is never offered, whatever a list says.
--
-- Run order: 005, after 004. Idempotent.
-- =============================================================================
SET NOCOUNT ON;
SET XACT_ABORT ON;
GO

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
GO

PRINT '005_AddCustomerTeasers: done';
GO
