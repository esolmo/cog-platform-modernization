// =============================================================================
// Reads the legacy COGDB (the containerized 2014 web site's SQL Server) through
// sqlcmd. Each query returns its rows as one JSON document (FOR JSON PATH).
// Read-only: nothing here writes to the legacy database.
//
//   LEGACY_SQLCMD        the whole sqlcmd command line, when not run through docker
//   LEGACY_SQL_CONTAINER container to docker exec into (default cog-legacy-web-sqlserver-1)
//   LEGACY_SA_PASSWORD   sa password (default: Cog-web-betting/.env.example's)
//   LEGACY_DB            database (default COGDB)
//   LEGACY_TIMEZONE      the zone the legacy times are kept in, as SQL Server names it
//                        (default Eastern Standard Time: the site's America/New_York)
// =============================================================================

import { spawnSync } from 'node:child_process'

export const legacySettings = (env = process.env) => ({
  sqlcmd: env.LEGACY_SQLCMD ? env.LEGACY_SQLCMD.split(' ').filter(Boolean) : null,
  container: env.LEGACY_SQL_CONTAINER ?? 'cog-legacy-web-sqlserver-1',
  saPassword: env.LEGACY_SA_PASSWORD ?? 'Local_Sa_Passw0rd!',
  database: env.LEGACY_DB ?? 'COGDB',
  timeZone: env.LEGACY_TIMEZONE ?? 'Eastern Standard Time',
})

function sqlcmdArgv(settings) {
  const base = settings.sqlcmd ?? ['docker', 'exec', '-i', settings.container, '/opt/mssql-tools18/bin/sqlcmd',
    '-S', 'localhost', '-U', 'sa', '-P', settings.saPassword, '-C']
  // -y 0: a JSON column is not cut at 256 characters; -b: an error fails sqlcmd.
  return [...base, '-d', settings.database, '-b', '-y', '0']
}

/** Runs one query whose single column is a FOR JSON document; returns the parsed rows. */
export function queryJson(settings, sql, run = spawnSync) {
  const [cmd, ...args] = sqlcmdArgv(settings)
  const result = run(cmd, args, {
    input: `SET NOCOUNT ON;\n${sql}\nGO\n`,
    encoding: 'utf8',
    maxBuffer: 64 * 1024 * 1024,
    env: { ...process.env, MSYS_NO_PATHCONV: '1' },
  })
  if (result.status !== 0) {
    throw new Error(`legacy query failed (${settings.container}/${settings.database}):\n${result.stdout ?? ''}\n${result.stderr ?? result.error ?? ''}`)
  }
  return parseRows(String(result.stdout))
}

/**
 * The rows between the markers asJson() puts around the document. sqlcmd adds a header and
 * may break a long value over lines; the lines join back into the document.
 */
export function parseRows(stdout) {
  const text = stdout.split(/\r?\n/).map((line) => line.trimEnd()).join('')
  const match = /<<rows<<(.*?)>>rows>>/s.exec(text)
  if (!match) throw new Error(`legacy query returned no rows document:\n${stdout.slice(0, 500)}`)
  return match[1] === '' ? [] : JSON.parse(match[1])
}

const asJson = (select) => `SELECT '<<rows<<' + ISNULL((${select} FOR JSON PATH, INCLUDE_NULL_VALUES), '') + '>>rows>>' AS rows;`

/** Agents: their login (an agent is also a Customer row), type, master and limits. */
export const AGENTS_SQL = asJson(`
  SELECT a.idAgent AS id, RTRIM(c.LoginName) AS loginName, a.AgentType AS agentType,
         COALESCE(a.idMasterAgent, CASE WHEN c.IdAgent <> a.idAgent THEN c.IdAgent END) AS masterId,
         RTRIM(i.NameFirst) AS nameFirst, RTRIM(i.NameLast) AS nameLast,
         ISNULL(a.ManageCreditLimitMax, 0) AS creditLimitMax, ISNULL(a.ManageWagerLimitMax, 0) AS wagerLimitMax,
         CAST(ISNULL(c.Active, 0) AS bit) AS active
  FROM dbo.Agent a
  JOIN dbo.Customer c ON c.idCustomer = a.idAgent
  LEFT JOIN dbo.CustomerInfo i ON i.IdCustomer = a.idAgent
  ORDER BY a.idAgent`)

/** Players: every customer that is not an agent, with its balance limits and teasers. */
export const PLAYERS_SQL = asJson(`
  SELECT c.idCustomer AS id, RTRIM(c.LoginName) AS loginName, c.IdAgent AS agentId,
         CAST(ISNULL(c.Active, 0) AS bit) AS active,
         RTRIM(i.NameFirst) AS nameFirst, RTRIM(i.NameLast) AS nameLast,
         ISNULL(b.CreditLimit, 0) AS creditLimitCents, ISNULL(b.WagerLimit, 0) AS wagerLimitCents,
         ISNULL(c.ParlayMaxBet, 0) AS parlayMaxBetCents, ISNULL(c.ParlayMaxPayout, 0) AS parlayMaxPayoutCents,
         ISNULL(c.TeaserMaxBet, 0) AS teaserMaxBetCents, ISNULL(c.MaxParlayLimit, 0) AS maxParlayLegs,
         (SELECT MAX(x.v) FROM dbo.MaxWagerProfileConfig m
            CROSS APPLY (VALUES (m.SpreadMaxInet), (m.MLineMaxInet), (m.TotalMaxInet)) x (v)
          WHERE m.IdMaxWagerProfile = c.IdMaxWagerProfile) AS profileMaxInternetWager,
         (SELECT STRING_AGG(CAST(t.IdTeaser AS varchar(10)), ',') FROM dbo.CustTeaser t
          WHERE t.IdCustomer = c.idCustomer) AS teaserIds
  FROM dbo.Customer c
  LEFT JOIN dbo.CustomerInfo i ON i.IdCustomer = c.idCustomer
  LEFT JOIN dbo.CustomerBalance b ON b.IdCustomer = c.idCustomer
  WHERE NOT EXISTS (SELECT 1 FROM dbo.Agent a WHERE a.idAgent = c.idCustomer)
  ORDER BY c.idCustomer`)

/**
 * Active games: open (status O) and not started yet, with their full-game line (store 1's
 * when there is one). Times are converted from the legacy zone to UTC.
 */
export const gamesSql = (timeZone) => {
  const zone = `N'${String(timeZone).replace(/'/g, "''")}'`
  return asJson(`
  SELECT g.GameNum AS gameNum, RTRIM(g.SportType) AS sportType, RTRIM(g.SportSubType) AS sportSubType,
         RTRIM(g.Team1ID) AS team1, RTRIM(g.Team2ID) AS team2, g.Team1RotNum AS team1RotNum,
         CONVERT(varchar(19), CAST(CAST(g.GameDateTime AS datetime2) AT TIME ZONE ${zone} AT TIME ZONE 'UTC' AS datetime2), 126) + 'Z' AS gameDateUtc,
         RTRIM(l.FavoredTeamID) AS favoredTeamId, l.Spread AS spread, l.SpreadAdj1 AS spreadAdj1, l.SpreadAdj2 AS spreadAdj2,
         l.TotalPoints AS totalPoints, l.TtlPtsAdj1 AS ttlPtsAdj1, l.TtlPtsAdj2 AS ttlPtsAdj2,
         l.MoneyLine1 AS moneyLine1, l.MoneyLine2 AS moneyLine2
  FROM dbo.tbGame g
  OUTER APPLY (SELECT TOP 1 * FROM dbo.GameLine gl
               WHERE gl.GameNum = g.GameNum AND gl.PeriodNumber = 0
               ORDER BY CASE WHEN gl.IdStore = 1 THEN 0 ELSE 1 END, gl.IdShade, gl.LineSeq DESC) l
  WHERE g.Status = 'O'
    AND CAST(g.GameDateTime AS datetime2) AT TIME ZONE ${zone} > SYSDATETIMEOFFSET()
  ORDER BY g.GameDateTime, g.GameNum`)
}

/** Teasers offered on the internet (not suspended, not call-unit only), with sports and pay card. */
export const TEASERS_SQL = asJson(`
  SELECT s.IdTeaser AS id, RTRIM(s.NameTeaser) AS name, RTRIM(s.Description) AS description,
         ISNULL(s.TeaserTies, 0) AS ties, s.MinPicks AS minPicks, s.MaxPicks AS maxPicks,
         s.BaseOfferingFlag AS baseOfferingFlag,
         JSON_QUERY((SELECT RTRIM(r.SportType) AS sportType, RTRIM(r.SportSubType) AS sportSubType,
                            r.WagerType AS wagerType, r.Points AS points, CAST(ISNULL(r.Allow, 1) AS bit) AS allow
                     FROM dbo.TeaserSportSpecs r WHERE r.IdTeaser = s.IdTeaser FOR JSON PATH)) AS sportRules,
         JSON_QUERY((SELECT p.GamesPicked AS gamesPicked, p.GamesWon AS gamesWon, p.MoneyLine AS moneyLine, p.ToBase AS toBase
                     FROM dbo.TeaserPayCard p WHERE p.IdTeaser = s.IdTeaser FOR JSON PATH)) AS payCard
  FROM dbo.TeaserSpecs s
  WHERE ISNULL(s.SuspendFlag, 'N') <> 'Y' AND ISNULL(s.CallUnitOnlyFlag, 'N') <> 'Y'
  ORDER BY s.IdTeaser`)

/** Everything the import needs, read in one go. */
export function readLegacy(settings = legacySettings(), run = spawnSync) {
  return {
    agents: queryJson(settings, AGENTS_SQL, run),
    players: queryJson(settings, PLAYERS_SQL, run).map((p) => ({
      ...p,
      teaserIds: p.teaserIds ? String(p.teaserIds).split(',').map(Number) : [],
    })),
    games: queryJson(settings, gamesSql(settings.timeZone), run),
    teasers: queryJson(settings, TEASERS_SQL, run).map((t) => ({ ...t, sportRules: t.sportRules ?? [], payCard: t.payCard ?? [] })),
  }
}
