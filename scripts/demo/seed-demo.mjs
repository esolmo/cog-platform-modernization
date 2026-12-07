#!/usr/bin/env node
// =============================================================================
// Demo data (DEV / DEMO ONLY): an agent hierarchy, players, games with lines in
// several sports and one login per staff role, on top of scripts/e2e/seed.mjs
// (which must run first: it loads the sport types and the lottery drawings).
//
//   demomaster              MasterAgent  ─┬─ demosub1  SubAgent ── player01..player05
//                                         └─ demosub2  SubAgent ── player06..player10
//   player01..player10      Customer (CustomerWeb), credit limits 500-5,000
//   NFL NCAAF NBA NCAAB MLB NHL SOC FIGHT TEN   games over the next days, with
//                           spread / total / moneyline as the sport uses them
//   staff: demoadmin Admin · superadmin1 SuperAdmin · supervisor1 Supervisor
//          linesmgr1 LinesManager · linesmaker1 LinesMaker · betmaker1/betmaker2 TicketWriter
//          agentmgr1 AgentManager · cashier1 Cashier · reports1 ReportsViewer
//          lotterymgr1 LotteryManager · readonly1 ReadOnly
//
// Every login uses the password DEMO_PASSWORD (default P@ssw0rd!). Everything goes
// through the services' APIs. Idempotent: existing rows are kept and passwords reset.
//
// Usage:  node scripts/demo/seed-demo.mjs        (same URL overrides as the e2e seed)
// =============================================================================

import { resolve } from 'node:path'
import { fileURLToPath } from 'node:url'
import { api, findAuthUser, itemsOf, login, loginAdmin, makeLog, resetPassword, urls, waitForServices } from '../lib/seed-client.mjs'

const log = makeLog('demo')
const PASSWORD = process.env.DEMO_PASSWORD ?? 'P@ssw0rd!'
const CREATED_BY = 'demo-seed'

// ─── Data ────────────────────────────────────────────────────────────────────

export const MASTER_AGENT = { loginName: 'demomaster', name: 'Demo Master Agent', creditLimitMax: 250_000, wagerLimitMax: 25_000 }
export const SUB_AGENTS = [
  { loginName: 'demosub1', name: 'Demo Sub-Agent North', creditLimitMax: 100_000, wagerLimitMax: 10_000 },
  { loginName: 'demosub2', name: 'Demo Sub-Agent South', creditLimitMax: 100_000, wagerLimitMax: 10_000 },
]

/** player01..player10: the first five under demosub1, the rest under demosub2. */
export const PLAYERS = Array.from({ length: 10 }, (_, i) => {
  const n = i + 1
  const creditLimit = [500, 1000, 2500, 5000, 1500][i % 5]
  return {
    loginName: `player${String(n).padStart(2, '0')}`,
    subAgent: SUB_AGENTS[i < 5 ? 0 : 1].loginName,
    creditLimit,
    wagerLimit: creditLimit / 2,
  }
})

/** One login per staff role (auth-service roles; see auth-service's StaffRoles migration). */
export const STAFF = [
  { loginName: 'demoadmin', role: 'Admin' },
  { loginName: 'superadmin1', role: 'SuperAdmin' },
  { loginName: 'supervisor1', role: 'Supervisor' },
  { loginName: 'linesmgr1', role: 'LinesManager' },
  { loginName: 'linesmaker1', role: 'LinesMaker' },
  { loginName: 'betmaker1', role: 'TicketWriter' },
  { loginName: 'betmaker2', role: 'TicketWriter' },
  { loginName: 'agentmgr1', role: 'AgentManager' },
  { loginName: 'cashier1', role: 'Cashier' },
  { loginName: 'reports1', role: 'ReportsViewer' },
  { loginName: 'lotterymgr1', role: 'LotteryManager' },
  { loginName: 'readonly1', role: 'ReadOnly' },
]

/**
 * Games by sport code (06_betting_sport_types.sql). daysAhead/hourUtc place the game;
 * spread is the home team's (negative: home favoured); ml is [home, away].
 */
export const GAMES = [
  { sport: 'NFL', away: 'Chiefs', home: 'Bills', daysAhead: 3, hourUtc: 18, spread: -2.5, total: 47.5, ml: [-135, 115] },
  { sport: 'NFL', away: '49ers', home: 'Packers', daysAhead: 3, hourUtc: 21, spread: 1.5, total: 44.5, ml: [105, -125] },
  { sport: 'NFL', away: 'Ravens', home: 'Bengals', daysAhead: 4, hourUtc: 1, spread: 3, total: 50.5, ml: [130, -150] },
  { sport: 'NCAAF', away: 'Michigan', home: 'Ohio State', daysAhead: 2, hourUtc: 17, spread: -6.5, total: 45, ml: [-240, 195] },
  { sport: 'NCAAF', away: 'Texas', home: 'Georgia', daysAhead: 2, hourUtc: 20, spread: -3, total: 52.5, ml: [-150, 130] },
  { sport: 'NBA', away: 'Celtics', home: 'Lakers', daysAhead: 1, hourUtc: 3, spread: 4.5, total: 228.5, ml: [160, -190] },
  { sport: 'NBA', away: 'Nuggets', home: 'Knicks', daysAhead: 1, hourUtc: 0, spread: -1.5, total: 221, ml: [-125, 105] },
  { sport: 'NBA', away: 'Warriors', home: 'Suns', daysAhead: 2, hourUtc: 2, spread: -3.5, total: 232.5, ml: [-160, 135] },
  { sport: 'NCAAB', away: 'Duke', home: 'North Carolina', daysAhead: 1, hourUtc: 23, spread: -2, total: 151.5, ml: [-130, 110] },
  { sport: 'MLB', away: 'Yankees', home: 'Red Sox', daysAhead: 1, hourUtc: 23, spread: 1.5, total: 9, ml: [120, -140] },
  { sport: 'MLB', away: 'Dodgers', home: 'Padres', daysAhead: 2, hourUtc: 2, spread: 1.5, total: 8, ml: [115, -135] },
  { sport: 'NHL', away: 'Maple Leafs', home: 'Bruins', daysAhead: 1, hourUtc: 0, spread: -1.5, total: 6, ml: [-145, 125] },
  { sport: 'NHL', away: 'Oilers', home: 'Avalanche', daysAhead: 2, hourUtc: 2, spread: -1.5, total: 6.5, ml: [-120, 100] },
  { sport: 'SOC', away: 'Liverpool', home: 'Arsenal', daysAhead: 4, hourUtc: 15, total: 2.5, ml: [140, 180] },
  { sport: 'SOC', away: 'Barcelona', home: 'Real Madrid', daysAhead: 5, hourUtc: 20, total: 3, ml: [125, 200] },
  { sport: 'FIGHT', away: 'Rivera', home: 'Okafor', daysAhead: 6, hourUtc: 3, ml: [-210, 175] },
  { sport: 'TEN', away: 'Moreau', home: 'Lindqvist', daysAhead: 2, hourUtc: 14, ml: [-160, 135] },
]

// ─── Agents and players ──────────────────────────────────────────────────────

async function allAgents(adminToken) {
  const { data } = await api('GET', `${urls.accounts}/api/agents`, { token: adminToken })
  return itemsOf(data)
}

/** Creates the agent (accounts-service provisions its login) unless it exists; returns it. */
async function ensureAgent(adminToken, spec, agentType, parent) {
  let agent = (await allAgents(adminToken)).find((a) => a.loginName === spec.loginName)
  if (agent) {
    log(`agent ${spec.loginName} exists (accounts id ${agent.id})`)
  } else {
    const { data } = await api('POST', `${urls.accounts}/api/agents`, {
      token: adminToken,
      body: { ...spec, agentType, parentAgentId: parent?.id ?? null, createdBy: CREATED_BY },
    })
    agent = data
    log(`created ${agentType} agent ${spec.loginName} (accounts id ${agent.id})${parent ? ` under ${parent.loginName}` : ''}`)
  }
  const role = agentType === 'Master' ? 'MasterAgent' : 'SubAgent'
  await ensureLogin(adminToken, { loginName: spec.loginName, userType: 'Agent', domainEntityId: agent.id, role })
  return agent
}

async function ensurePlayer(adminToken, spec, agent) {
  const { data } = await api('GET', `${urls.accounts}/api/customers?search=${spec.loginName}&pageSize=100`, { token: adminToken })
  let customer = itemsOf(data).find((c) => c.loginName === spec.loginName)
  if (customer) {
    log(`player ${spec.loginName} exists (accounts id ${customer.id})`)
  } else {
    const res = await api('POST', `${urls.accounts}/api/customers`, {
      token: adminToken,
      body: {
        loginName: spec.loginName,
        agentId: agent.id,
        email: `${spec.loginName}@demo.cog.local`,
        creditLimit: spec.creditLimit,
        hardCreditLimit: spec.creditLimit,
        wagerLimit: spec.wagerLimit,
        maxStraightWager: spec.wagerLimit,
        maxParlayWager: spec.wagerLimit / 2,
        maxParlayPayout: spec.creditLimit * 5,
        maxTeaserWager: spec.wagerLimit / 2,
        maxIfBetWager: spec.wagerLimit / 2,
        createdBy: CREATED_BY,
      },
    })
    customer = res.data
    log(`created player ${spec.loginName} under ${agent.loginName} (accounts id ${customer.id}, credit ${spec.creditLimit})`)
  }
  await ensureLogin(adminToken, { loginName: spec.loginName, userType: 'Customer', domainEntityId: customer.id, role: 'CustomerWeb' })
}

// ─── Logins ──────────────────────────────────────────────────────────────────

/**
 * Makes sure the auth-service login exists, holds <role> and logs in with the demo
 * password (an existing login, e.g. one accounts-service provisioned with a temporary
 * password, gets the demo password set by the administrator reset).
 */
async function ensureLogin(adminToken, { loginName, userType, domainEntityId, role }) {
  let user = await findAuthUser(adminToken, loginName)
  if (!user) {
    const { data } = await api('POST', `${urls.auth}/api/users`, {
      token: adminToken,
      body: {
        loginName,
        password: PASSWORD,
        email: `${loginName}@demo.cog.local`,
        userType,
        domainEntityId,
        roleNames: [role],
        createdBy: CREATED_BY,
      },
    })
    user = data
    log(`created ${role} login ${loginName}`)
  }
  if (!(await login(loginName, PASSWORD))) {
    await resetPassword(adminToken, user.id, PASSWORD)
    log(`set the demo password for ${loginName}`)
    if (!(await login(loginName, PASSWORD))) throw new Error(`${loginName} cannot log in with the demo password`)
  }
}

// ─── Games and lines ─────────────────────────────────────────────────────────

/** The game's start: <daysAhead> days from today (UTC) at <hourUtc>. */
export function gameDate({ daysAhead, hourUtc }, now = new Date()) {
  const date = new Date(Date.UTC(now.getUTCFullYear(), now.getUTCMonth(), now.getUTCDate() + daysAhead, hourUtc))
  return date.toISOString()
}

async function ensureGame(adminToken, sportsByCode, spec, rotation) {
  const sport = sportsByCode.get(spec.sport)
  if (!sport) throw new Error(`sport ${spec.sport} missing in betting-service - was 06_betting_sport_types.sql applied?`)

  const { data } = await api('GET', `${urls.betting}/api/games?sportTypeId=${sport.id}&pageSize=200`, { token: adminToken })
  let game = itemsOf(data).find(
    (g) => g.homeTeam === spec.home && g.awayTeam === spec.away && new Date(g.gameDate) > new Date(),
  )
  if (game) {
    log(`${spec.sport} ${spec.away} @ ${spec.home} exists (id ${game.id})`)
  } else {
    const res = await api('POST', `${urls.betting}/api/games`, {
      token: adminToken,
      body: {
        sportTypeId: sport.id,
        homeTeam: spec.home,
        awayTeam: spec.away,
        gameDate: gameDate(spec),
        rotationNumber: String(rotation),
        periods: [{ periodDescription: 'Game', periodNumber: 0 }],
      },
    })
    game = res.data
    log(`created ${spec.sport} ${spec.away} @ ${spec.home} (id ${game.id})`)
  }

  const period = game.periods?.[0]
  if (!period) throw new Error(`game ${game.id} has no periods`)
  const lines = period.lines ?? {}
  const base = `${urls.betting}/api/lines/${period.id}`
  if (spec.spread !== undefined && !lines.offeringSpread)
    await api('PUT', `${base}/spread`, { token: adminToken, body: { spread: spec.spread, juice: -110 } })
  if (spec.total !== undefined && !lines.offeringTotal)
    await api('PUT', `${base}/total`, { token: adminToken, body: { total: spec.total, overJuice: -110, underJuice: -110 } })
  if (spec.ml && !lines.offeringMoneyLine)
    await api('PUT', `${base}/moneyline`, { token: adminToken, body: { homeMoneyLine: spec.ml[0], awayMoneyLine: spec.ml[1] } })
}

// ─── Main ────────────────────────────────────────────────────────────────────

async function main() {
  await waitForServices(['auth', 'accounts', 'betting'])
  const adminToken = await loginAdmin()

  const master = await ensureAgent(adminToken, MASTER_AGENT, 'Master', null)
  const subAgents = new Map()
  for (const spec of SUB_AGENTS) subAgents.set(spec.loginName, await ensureAgent(adminToken, spec, 'SubAgent', master))
  for (const spec of PLAYERS) await ensurePlayer(adminToken, spec, subAgents.get(spec.subAgent))

  for (const spec of STAFF) await ensureLogin(adminToken, { loginName: spec.loginName, userType: 'Employee', role: spec.role })

  const { data: sports } = await api('GET', `${urls.betting}/api/games/sports`, { token: adminToken })
  const sportsByCode = new Map(itemsOf(sports).map((s) => [s.code, s]))
  let rotation = 501
  for (const spec of GAMES) {
    await ensureGame(adminToken, sportsByCode, spec, rotation)
    rotation += 2
  }

  log(`done: 1 master agent, ${SUB_AGENTS.length} sub-agents, ${PLAYERS.length} players, ${STAFF.length} staff logins, ${GAMES.length} games`)
}

// Run only when executed directly (the unit tests import the data).
if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  main().catch((err) => {
    console.error(`[demo] FAILED: ${err.message}`)
    process.exit(1)
  })
}
