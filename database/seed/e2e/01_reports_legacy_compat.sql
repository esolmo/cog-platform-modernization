-- =============================================================================
-- E2E seed: legacy-compatible COGDB for reports-service  (DEV / CI ONLY)
--
-- reports-service queries the original 2014 COGDB schema directly (stored procs
-- rptBetMakerActivity / ICBBSearchAgent / ICBBSearchCust / rptPackageTracker,
-- tables Customer / UpdatedCustomerTransaction). The real schema is far too large
-- to stand up locally, so this script creates a minimal stand-in that exposes the
-- same object names and result columns, backed by *Seed tables.
--
-- The rows below are exactly what reports-ui/e2e/reports-flow.spec.ts asserts on
-- (agent1 / "E2E Test Agent", e2eplayer1 / "E2E Player One", DOC-E2E-1/2 totalling
-- $150.00, REF-E2E-1). Dates are fixed in August 2026 to match the spec's range.
--
-- Mirrors CreateLegacyCompatSchemaAsync() in
-- reports-service/tests/Integration/ReportsIntegrationTests.cs — keep in sync.
--
-- NEVER run this against a real legacy COGDB: it creates objects named like the
-- production procedures. The guard below refuses if a real legacy table exists.
-- Idempotent: safe to re-run.
-- =============================================================================
SET NOCOUNT ON;
GO

IF DB_ID('COGDB') IS NULL CREATE DATABASE [COGDB];
GO

USE [COGDB];
GO

-- Safety guard: a real legacy COGDB has hundreds of objects, e.g. dbo.Agent.
IF OBJECT_ID('dbo.Agent') IS NOT NULL
BEGIN
    RAISERROR('COGDB looks like a real legacy database (dbo.Agent exists) - refusing to seed E2E stand-in objects.', 16, 1);
    SET NOEXEC ON;
END
GO

-- ─── Tables ──────────────────────────────────────────────────────────────────

IF OBJECT_ID('dbo.Customer') IS NULL
CREATE TABLE dbo.Customer (
    idCustomer INT NOT NULL PRIMARY KEY,
    LoginName  VARCHAR(20) NOT NULL,
    IdAgent    INT NOT NULL
);

IF OBJECT_ID('dbo.UpdatedCustomerTransaction') IS NULL
CREATE TABLE dbo.UpdatedCustomerTransaction (
    Id              INT IDENTITY PRIMARY KEY,
    idCustomer      INT NOT NULL,
    UpdatedDateTime DATETIME NOT NULL,
    TranType        VARCHAR(50) NULL,
    Amount          DECIMAL(18,2) NULL,
    Description     VARCHAR(200) NULL,
    Reference       VARCHAR(50) NULL
);

IF OBJECT_ID('dbo.WagerActivitySeed') IS NULL
CREATE TABLE dbo.WagerActivitySeed (
    DocumentNumber VARCHAR(20) NOT NULL,
    LoginId        VARCHAR(20) NOT NULL,
    TranDateTime   DATETIME NOT NULL,
    TranType       VARCHAR(50) NOT NULL,
    Amount         DECIMAL(18,2) NOT NULL,
    Description    VARCHAR(200) NULL,
    GradeNum       INT NULL
);

IF OBJECT_ID('dbo.AgentSearchSeed') IS NULL
CREATE TABLE dbo.AgentSearchSeed (
    IdAgent        INT NOT NULL,
    AgentLoginName VARCHAR(20) NOT NULL,
    FullName       VARCHAR(100) NULL,
    Email          VARCHAR(100) NULL,
    IsActive       BIT NULL
);

IF OBJECT_ID('dbo.CustomerSearchSeed') IS NULL
CREATE TABLE dbo.CustomerSearchSeed (
    idCustomer INT NOT NULL,
    LoginName  VARCHAR(20) NOT NULL,
    FullName   VARCHAR(100) NULL,
    IdAgent    INT NOT NULL,
    Balance    DECIMAL(18,2) NULL
);

IF OBJECT_ID('dbo.PackageTrackerSeed') IS NULL
CREATE TABLE dbo.PackageTrackerSeed (
    DocumentNumber INT NOT NULL,
    TranDate       DATETIME NOT NULL,
    Amount         DECIMAL(18,2) NULL,
    Status         VARCHAR(50) NULL,
    PackageTo      VARCHAR(100) NULL,
    Reference      VARCHAR(50) NULL,
    PackageService VARCHAR(50) NULL
);
GO

-- ─── Function / procedures (same signatures as legacy COGDB) ─────────────────

-- Minimal stand-in: returns only the input agent (no recursive descendant walk).
CREATE OR ALTER FUNCTION dbo.fn_GetSubAgentHierarchyByID(@IdAgent INT)
RETURNS TABLE
AS
RETURN (SELECT @IdAgent AS idAgent);
GO

CREATE OR ALTER PROCEDURE dbo.rptBetMakerActivity
    @LoginId VARCHAR(20), @from DATETIME, @to DATETIME
AS
BEGIN
    SELECT DocumentNumber, TranDateTime, TranType, Amount, Description, GradeNum
    FROM dbo.WagerActivitySeed
    WHERE LoginId = @LoginId AND TranDateTime >= @from AND TranDateTime <= @to;
END
GO

CREATE OR ALTER PROCEDURE dbo.ICBBSearchAgent
    @IdAgent INT, @Search VARCHAR(10)
AS
BEGIN
    SELECT IdAgent, AgentLoginName, FullName, Email, IsActive
    FROM dbo.AgentSearchSeed
    WHERE AgentLoginName LIKE '%' + @Search + '%';
END
GO

CREATE OR ALTER PROCEDURE dbo.ICBBSearchCust
    @IdAgent INT, @Search VARCHAR(10)
AS
BEGIN
    SELECT idCustomer, LoginName, FullName, IdAgent, Balance
    FROM dbo.CustomerSearchSeed
    WHERE LoginName LIKE '%' + @Search + '%';
END
GO

CREATE OR ALTER PROCEDURE dbo.rptPackageTracker
    @viewDep INT, @fromDate DATETIME, @toDate DATETIME, @agentDes INT
AS
BEGIN
    SELECT DocumentNumber, TranDate, Amount, Status, PackageTo, Reference, PackageService
    FROM dbo.PackageTrackerSeed
    WHERE TranDate >= @fromDate AND TranDate <= @toDate;
END
GO

-- ─── E2E fixture rows ────────────────────────────────────────────────────────

IF NOT EXISTS (SELECT 1 FROM dbo.WagerActivitySeed WHERE DocumentNumber = 'DOC-E2E-1')
    INSERT INTO dbo.WagerActivitySeed (DocumentNumber, LoginId, TranDateTime, TranType, Amount, Description, GradeNum)
    VALUES ('DOC-E2E-1', 'agent1', '2026-08-29T22:00:00', 'Straight', 50.00, 'Pick 3 ticket', 0);

IF NOT EXISTS (SELECT 1 FROM dbo.WagerActivitySeed WHERE DocumentNumber = 'DOC-E2E-2')
    INSERT INTO dbo.WagerActivitySeed (DocumentNumber, LoginId, TranDateTime, TranType, Amount, Description, GradeNum)
    VALUES ('DOC-E2E-2', 'agent1', '2026-08-30T22:00:00', 'Parlay', 100.00, '3-team parlay', 1);

IF NOT EXISTS (SELECT 1 FROM dbo.Customer WHERE idCustomer = 901)
    INSERT INTO dbo.Customer (idCustomer, LoginName, IdAgent) VALUES (901, 'e2eplayer1', 1);

IF NOT EXISTS (SELECT 1 FROM dbo.UpdatedCustomerTransaction WHERE Reference = 'REF-E2E-1')
    INSERT INTO dbo.UpdatedCustomerTransaction (idCustomer, UpdatedDateTime, TranType, Amount, Description, Reference)
    VALUES (901, '2026-08-30T22:00:00', 'Adjustment', 25.00, 'Manual credit', 'REF-E2E-1');

IF NOT EXISTS (SELECT 1 FROM dbo.AgentSearchSeed WHERE IdAgent = 1)
    INSERT INTO dbo.AgentSearchSeed (IdAgent, AgentLoginName, FullName, Email, IsActive)
    VALUES (1, 'agent1', 'E2E Test Agent', 'agent1@cog.local', 1);

IF NOT EXISTS (SELECT 1 FROM dbo.CustomerSearchSeed WHERE idCustomer = 901)
    INSERT INTO dbo.CustomerSearchSeed (idCustomer, LoginName, FullName, IdAgent, Balance)
    VALUES (901, 'e2eplayer1', 'E2E Player One', 1, 150.00);

IF NOT EXISTS (SELECT 1 FROM dbo.PackageTrackerSeed WHERE DocumentNumber = 7001)
    INSERT INTO dbo.PackageTrackerSeed (DocumentNumber, TranDate, Amount, Status, PackageTo, Reference, PackageService)
    VALUES (7001, '2026-08-30T22:00:00', 200.00, 'Delivered', 'Agent X', 'PKG-E2E-1', 'FedEx');
GO

SET NOEXEC OFF;
GO
