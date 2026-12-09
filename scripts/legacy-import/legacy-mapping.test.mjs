// Unit tests for the legacy import's mapping rules (node --test scripts/).
import { test } from 'node:test'
import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { resolve } from 'node:path'
import {
  DEFAULT_AGENT_LIMITS, agentKind, agentRequest, americanPrice, displayName, dollars, gameFromLegacy, orderAgents,
  playerLimits, playerRequest, sportCode, teaserRequest,
} from './legacy-mapping.mjs'
import { gamesSql, parseRows, queryJson } from './legacy-source.mjs'
import { repoRoot } from '../lib/seed-client.mjs'

test('legacy agent types become accounts-service types and auth-service roles', () => {
  assert.deepEqual(agentKind('M'), { agentType: 'Master', role: 'MasterAgent' })
  assert.deepEqual(agentKind('a '), { agentType: 'Agent', role: 'Agent' })
  assert.deepEqual(agentKind('S'), { agentType: 'SubAgent', role: 'SubAgent' })
  assert.throws(() => agentKind('X'), /unknown legacy agent type 'X'/)
  assert.throws(() => agentKind(null), /unknown legacy agent type/)
})

test('masters come before their agents, whatever order the rows are in', () => {
  const rows = [
    { id: 4, masterId: 3 }, { id: 3, masterId: 1 }, { id: 1, masterId: null }, { id: 9, masterId: 77 }, { id: 5, masterId: 5 },
  ]
  assert.deepEqual(orderAgents(rows).map((a) => a.id), [1, 3, 4, 9, 5])
  assert.throws(() => orderAgents([{ id: 1, masterId: 2 }, { id: 2, masterId: 1 }]), /form a loop/)
})

test('an agent keeps its legacy limits, or gets its type defaults when the legacy row has none', () => {
  const master = agentRequest({ loginName: 'BOSS', agentType: 'M', nameFirst: 'Big', nameLast: ' Boss ', creditLimitMax: 0, wagerLimitMax: 0 }, null, 'me')
  assert.deepEqual(master, {
    loginName: 'BOSS', name: 'Big Boss', agentType: 'Master', parentAgentId: null, ...DEFAULT_AGENT_LIMITS.Master, createdBy: 'me',
  })
  const agent = agentRequest({ loginName: 'AG1', agentType: 'A', creditLimitMax: 7000, wagerLimitMax: 700 }, 12, 'me')
  assert.equal(agent.parentAgentId, 12)
  assert.equal(agent.creditLimitMax, 7000)
  assert.equal(agent.wagerLimitMax, 700)
  assert.equal(agent.name, 'AG1')
  assert.equal(displayName({ loginName: 'X', nameFirst: null, nameLast: '' }), 'X')
})

test("a player's legacy amounts are cents; its straight limit falls back to its max-wager profile", () => {
  const player = {
    loginName: 'DEMO101', creditLimitCents: 500000, wagerLimitCents: 0, parlayMaxBetCents: 20000, parlayMaxPayoutCents: 1000000,
    teaserMaxBetCents: 15050, maxParlayLegs: 6, profileMaxInternetWager: 500,
  }
  assert.deepEqual(playerLimits(player), {
    creditLimit: 5000, hardCreditLimit: 5000, wagerLimit: 500, maxStraightWager: 500, maxParlayWager: 200,
    maxParlayPayout: 10000, maxTeaserWager: 150.5, maxIfBetWager: 500, maxParlayLegs: 6,
  })
  assert.equal(playerLimits({ ...player, wagerLimitCents: 25000 }).wagerLimit, 250)
  assert.equal(playerLimits({ creditLimitCents: null }).wagerLimit, 0)
  assert.equal(dollars(undefined), 0)

  const request = playerRequest(player, 33, 'me')
  assert.equal(request.email, 'demo101@legacy.cog.local')
  assert.equal(request.agentId, 33)
  assert.equal(request.maxParlayWager, 200)
  assert.equal(playerRequest(player, 33, 'me', 'example.test').email, 'demo101@example.test')
})

test('legacy sports map onto the seeded betting-service sport codes', () => {
  const seeded = readFileSync(resolve(repoRoot, 'database/seed/06_betting_sport_types.sql'), 'utf8')
  const codes = new Set([...seeded.matchAll(/\[Code\] = '(\w+)'/g)].map((m) => m[1]))
  const cases = [
    [['Football', 'NFL'], 'NFL'], [['Football', 'NCAA'], 'NCAAF'], [['Basketball', 'NBA'], 'NBA'],
    [['Basketball', 'College'], 'NCAAB'], [['Baseball', 'MLB'], 'MLB'], [['Hockey', 'NHL'], 'NHL'],
    [['Soccer', 'EPL'], 'SOC'], [['Boxing', ''], 'FIGHT'], [['MMA', 'UFC'], 'FIGHT'], [['Fighting', ''], 'FIGHT'],
    [['Tennis', 'ATP'], 'TEN'], [['Golf', 'PGA'], 'GOLF'],
  ]
  for (const [[type, sub], code] of cases) {
    assert.equal(sportCode(type, sub), code, `${type}/${sub}`)
    assert.ok(codes.has(code), `${code} is not a seeded sport`)
  }
  assert.equal(sportCode('Cricket', 'IPL'), null)
  assert.equal(sportCode(null, null), null)
})

const GAME = {
  gameNum: 900031, sportType: 'Football', sportSubType: 'NFL', team1: 'Buffalo Bills ', team2: 'Miami Dolphins', team1RotNum: 301,
  gameDateUtc: '2026-12-13T18:00:00Z', favoredTeamId: 'Buffalo Bills', spread: -3, spreadAdj1: -105, spreadAdj2: -115,
  totalPoints: 47.5, ttlPtsAdj1: -110, ttlPtsAdj2: -110, moneyLine1: -165, moneyLine2: 140,
}

test('a legacy game: Team1 visits, the spread becomes the home side\'s, prices carry over', () => {
  assert.deepEqual(gameFromLegacy(GAME), {
    sport: 'NFL', legacyGameNum: 900031, awayTeam: 'Buffalo Bills', homeTeam: 'Miami Dolphins',
    gameDate: '2026-12-13T18:00:00.000Z', rotationNumber: '301',
    spread: { spread: 3, juice: -115 },
    total: { total: 47.5, overJuice: -110, underJuice: -110 },
    moneyLine: { homeMoneyLine: 140, awayMoneyLine: -165 },
  })
  const homeFavoured = gameFromLegacy({ ...GAME, favoredTeamId: 'Miami Dolphins', spread: 6.5 })
  assert.deepEqual(homeFavoured.spread, { spread: -6.5, juice: -115 })
  assert.deepEqual(gameFromLegacy({ ...GAME, spread: 0, spreadAdj2: null }).spread, { spread: 0, juice: -110 })
})

test('a legacy game without a line, or with a broken price, offers only what it has', () => {
  const bare = gameFromLegacy({ ...GAME, team1RotNum: null, favoredTeamId: null, spread: null, totalPoints: null, moneyLine1: null, moneyLine2: 0 })
  assert.equal(bare.rotationNumber, null)
  assert.equal(bare.spread, null)
  assert.equal(bare.total, null)
  assert.equal(bare.moneyLine, null)
  assert.deepEqual(gameFromLegacy({ ...GAME, ttlPtsAdj1: 50 }).total, { total: 47.5, overJuice: -110, underJuice: -110 })
  assert.equal(gameFromLegacy({ ...GAME, sportType: 'Cricket' }).sport, null)
})

test('a pay card ratio (win:risk) is American odds', () => {
  assert.equal(americanPrice(10, 11), -110)
  assert.equal(americanPrice(10, 13), -130)
  assert.equal(americanPrice(18, 10), 180)
  assert.equal(americanPrice(10, 10), 100)
  assert.throws(() => americanPrice(0, 10), /not a ratio/)
})

test('a legacy teaser: its sports as betting-service rules, its pay card in American odds', () => {
  const sportIds = new Map([['NFL', 1], ['NBA', 3]])
  const legacy = {
    id: 1, name: '6 Pt Football ', description: 'NFL 6 points', ties: 0, minPicks: 2, maxPicks: 3, baseOfferingFlag: 'Y',
    sportRules: [
      { sportType: 'Football', sportSubType: 'NFL', wagerType: 'S', points: 6, allow: true },
      { sportType: 'Football', sportSubType: 'NFL', wagerType: 'L', points: 6, allow: true },
      { sportType: 'Football', sportSubType: 'NFL', wagerType: 'S', points: 7, allow: true },
      { sportType: 'Basketball', sportSubType: 'NBA', wagerType: 'S', points: 4, allow: false },
      { sportType: 'Cricket', sportSubType: 'IPL', wagerType: 'S', points: 4, allow: true },
      { sportType: 'Football', sportSubType: 'NFL', wagerType: 'M', points: 4, allow: true },
    ],
    payCard: [
      { gamesPicked: 2, gamesWon: 2, moneyLine: 10, toBase: 11 },
      { gamesPicked: 3, gamesWon: 3, moneyLine: 18, toBase: 10 },
      { gamesPicked: 4, gamesWon: 4, moneyLine: 30, toBase: 10 },
    ],
  }
  assert.deepEqual(teaserRequest(legacy, sportIds), {
    name: '6 Pt Football', description: 'NFL 6 points', ties: 'Push', minPicks: 2, maxPicks: 3, isBaseOffering: true,
    sportRules: [{ sportTypeId: 1, itemType: 'Spread', points: 6 }, { sportTypeId: 1, itemType: 'Total', points: 6 }],
    payCard: [{ legsPicked: 2, legsWon: 2, price: -110 }, { legsPicked: 3, legsWon: 3, price: 180 }],
  })
  const other = teaserRequest({ ...legacy, ties: 2, baseOfferingFlag: 'N', description: null, sportRules: undefined, payCard: undefined }, sportIds)
  assert.equal(other.ties, 'Loss')
  assert.equal(other.isBaseOffering, false)
  assert.equal(other.description, null)
  assert.deepEqual(other.sportRules, [])
  assert.deepEqual(other.payCard, [])
  assert.equal(teaserRequest({ ...legacy, ties: 1 }, sportIds).ties, 'Win')
  assert.equal(teaserRequest({ ...legacy, ties: 9 }, sportIds).ties, 'Push')
})

test("sqlcmd's output: the rows between the markers, even when the value is broken over lines", () => {
  const stdout = 'rows\n----\n<<rows<<[{"a":1},\n{"a":2}]>>rows>>   \n\n'
  assert.deepEqual(parseRows(stdout), [{ a: 1 }, { a: 2 }])
  assert.deepEqual(parseRows('<<rows<<>>rows>>'), [])
  assert.throws(() => parseRows('Msg 208, Invalid object name'), /no rows document/)
})

test('a legacy query runs sqlcmd in the legacy container and reports its failure', () => {
  const settings = { sqlcmd: null, container: 'legacy-sql', saPassword: 'pw', database: 'COGDB', timeZone: 'UTC' }
  let call
  const ok = (cmd, args, options) => {
    call = { cmd, args, options }
    return { status: 0, stdout: '<<rows<<[{"id":1}]>>rows>>' }
  }
  assert.deepEqual(queryJson(settings, 'SELECT 1', ok), [{ id: 1 }])
  assert.equal(call.cmd, 'docker')
  assert.deepEqual(call.args.slice(0, 3), ['exec', '-i', 'legacy-sql'])
  assert.ok(call.args.includes('COGDB') && call.args.includes('-b'))
  assert.match(call.options.input, /^SET NOCOUNT ON;\nSELECT 1\nGO\n$/)

  const custom = { ...settings, sqlcmd: ['sqlcmd', '-S', 'host'] }
  queryJson(custom, 'SELECT 1', ok)
  assert.equal(call.cmd, 'sqlcmd')
  assert.throws(() => queryJson(settings, 'SELECT 1', () => ({ status: 1, stdout: 'Login failed', stderr: '' })), /legacy query failed[\s\S]*Login failed/)
})

test('the games query converts times from the legacy zone, quoting the zone name', () => {
  const sql = gamesSql("Eastern Standard Time'; DROP TABLE x --")
  assert.match(sql, /AT TIME ZONE N'Eastern Standard Time''; DROP TABLE x --' AT TIME ZONE 'UTC'/)
  assert.match(sql, /g\.Status = 'O'/)
})
