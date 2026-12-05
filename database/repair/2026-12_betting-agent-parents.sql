/*
  Repair: betting-service agent parents (review finding #20, phase 0)

  Until this fix, accounts-service sent a new agent's parent as an accounts-service id, and
  betting-service looked that id up among its OWN agent ids. So an agent in betting-service may
  have no parent, or the wrong one. betting-service uses that tree to decide which wagers an
  agent may see.

  This script rebuilds Agents.ParentAgentId in the betting database from the tree in the accounts
  database, matching agents by login name. accounts-service owns the tree.

  Both databases must be on the same SQL Server instance (true for local dev and the single RDS
  instance in terraform).

  Usage (sqlcmd). All three variables are required; Apply=0 is a dry run that changes nothing.
  (They are not defaulted in the script: a :setvar here would override the command line.)
    sqlcmd -S <server> -U <user> -P <password> -i 2026-12_betting-agent-parents.sql ^
           -v AccountsDb=CogAccounts BettingDb=COGDB_Betting Apply=0
  Review the output, then run again with Apply=1.

  Output:
    1. Changes: agents whose parent will be (or was) corrected.
    2. Cannot fix: the accounts parent was never provisioned into betting-service. Provision it
       first (re-saving the agent in accounts-service, or calling POST /api/internal/agents), then
       re-run this script.
    3. Unmatched: betting agents with no accounts agent of the same login. Review by hand.
  The script is idempotent: a second run with Apply=1 reports no changes.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @Apply bit = $(Apply);

IF OBJECT_ID('tempdb..#ParentFix') IS NOT NULL DROP TABLE #ParentFix;

SELECT
    b.Id                AS BettingAgentId,
    b.LoginName         AS LoginName,
    b.ParentAgentId     AS CurrentParentId,
    cur.LoginName       AS CurrentParentLogin,
    ap.LoginName        AS ExpectedParentLogin,
    bp.Id               AS ExpectedParentId
INTO #ParentFix
FROM [$(BettingDb)].dbo.Agents b
JOIN [$(AccountsDb)].dbo.Agent a          ON a.LoginName = b.LoginName
LEFT JOIN [$(AccountsDb)].dbo.Agent ap    ON ap.idAgent = a.ParentAgentId
LEFT JOIN [$(BettingDb)].dbo.Agents bp    ON bp.LoginName = ap.LoginName
LEFT JOIN [$(BettingDb)].dbo.Agents cur   ON cur.Id = b.ParentAgentId;

PRINT '== 1. Changes (' + CASE WHEN @Apply = 1 THEN 'APPLYING' ELSE 'DRY RUN, nothing changed' END + ')';
SELECT LoginName, CurrentParentLogin, ExpectedParentLogin, CurrentParentId, ExpectedParentId
FROM #ParentFix
WHERE NOT (ExpectedParentLogin IS NOT NULL AND ExpectedParentId IS NULL)   -- fixable only
  AND ISNULL(CurrentParentId, -1) <> ISNULL(ExpectedParentId, -1)
ORDER BY LoginName;

PRINT '== 2. Cannot fix: accounts parent not provisioned in betting-service';
SELECT LoginName, ExpectedParentLogin
FROM #ParentFix
WHERE ExpectedParentLogin IS NOT NULL AND ExpectedParentId IS NULL
ORDER BY LoginName;

PRINT '== 3. Unmatched: betting agents unknown to accounts-service';
SELECT b.Id, b.LoginName, b.ParentAgentId
FROM [$(BettingDb)].dbo.Agents b
WHERE NOT EXISTS (SELECT 1 FROM [$(AccountsDb)].dbo.Agent a WHERE a.LoginName = b.LoginName)
ORDER BY b.LoginName;

IF @Apply = 1
BEGIN
    BEGIN TRANSACTION;

    UPDATE b
    SET b.ParentAgentId = f.ExpectedParentId,
        b.UpdatedAt     = SYSUTCDATETIME()
    FROM [$(BettingDb)].dbo.Agents b
    JOIN #ParentFix f ON f.BettingAgentId = b.Id
    WHERE NOT (f.ExpectedParentLogin IS NOT NULL AND f.ExpectedParentId IS NULL)
      AND ISNULL(f.CurrentParentId, -1) <> ISNULL(f.ExpectedParentId, -1);

    PRINT CONCAT('Updated ', @@ROWCOUNT, ' agent(s).');
    COMMIT TRANSACTION;
END

DROP TABLE #ParentFix;
