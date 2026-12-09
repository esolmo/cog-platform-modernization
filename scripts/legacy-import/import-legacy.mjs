#!/usr/bin/env node
// =============================================================================
// Legacy import (DEV / DEMO ONLY): copies the legacy web site's agents,
// sub-agents, players, active games and teasers from its COGDB into the modern
// services, through their APIs, and resets every imported login's password.
//
//   legacy COGDB (Cog-web-betting container)        modern services
//   Agent + Customer (agent rows)  ───────────────► accounts-service agents + auth-service logins
//   Customer (players), balances, limits  ────────► accounts-service customers + logins
//   TeaserSpecs / TeaserSportSpecs / PayCard  ────► betting-service teasers
//   CustTeaser  ──────────────────────────────────► betting-service customer teaser lists
//   tbGame (open, not started) + GameLine  ───────► betting-service games and lines
//
// Only active agents and players are imported. Everything is matched by login
// name (accounts), name (teasers) or sport, teams and start time (games), so a
// second run changes nothing but the lines and the limits it brings back in step.
//
// Usage:  node --env-file=demo/urls.env scripts/legacy-import/import-legacy.mjs
//   IMPORT_PASSWORD   password set on every imported login (default P@ssw0rd!)
//   LEGACY_*          where the legacy database is (see legacy-source.mjs)
// =============================================================================

import { resolve } from 'node:path'
import { fileURLToPath } from 'node:url'
import { api, ensureLogin, itemsOf, loginAdmin, makeLog, urls, waitForServices } from '../lib/seed-client.mjs'
import { agentKind, agentRequest, gameFromLegacy, orderAgents, playerLimits, playerRequest, teaserRequest } from './legacy-mapping.mjs'
import { legacySettings, readLegacy } from './legacy-source.mjs'

export const CREATED_BY = 'legacy-import'
export const EMAIL_DOMAIN = 'legacy.cog.local'

const sameLogin = (a, b) => String(a).toLowerCase() === String(b).toLowerCase()

/** A service time in ms; one without an offset is UTC (older betting-service builds sent none). */
export const utcMillis = (text) => new Date(/(Z|[+-]\d\d:?\d\d)$/.test(text) ? text : `${text}Z`).getTime()

/** The modern services, as the import uses them (a fake one stands in for it in the tests). */
export function serviceClient(adminToken) {
  const call = (method, url, options = {}) => api(method, url, { token: adminToken, ...options })
  return {
    agents: async () => itemsOf((await call('GET', `${urls.accounts}/api/agents`)).data),
    createAgent: async (body) => (await call('POST', `${urls.accounts}/api/agents`, { body })).data,
    findCustomer: async (loginName) =>
      itemsOf((await call('GET', `${urls.accounts}/api/customers?search=${encodeURIComponent(loginName)}&pageSize=100`)).data)
        .find((c) => sameLogin(c.loginName, loginName)) ?? null,
    createCustomer: async (body) => (await call('POST', `${urls.accounts}/api/customers`, { body })).data,
    setCreditLimits: (id, body) => call('PUT', `${urls.accounts}/api/customers/${id}/credit-limits`, { body }),
    setWagerLimits: (id, body) => call('PUT', `${urls.accounts}/api/customers/${id}/wager-limits`, { body }),
    ensureLogin: (spec, options) => ensureLogin(adminToken, spec, options),
    sports: async () => itemsOf((await call('GET', `${urls.betting}/api/games/sports`)).data),
    teasers: async () => itemsOf((await call('GET', `${urls.betting}/api/teasers?includeSuspended=true`)).data),
    createTeaser: async (body) => call('POST', `${urls.betting}/api/teasers`, { body, allow: [400, 422] }),
    setCustomerTeasers: (customerId, teaserIds) =>
      call('PUT', `${urls.betting}/api/customers/${customerId}/teasers`, { body: { teaserIds } }),
    games: async (sportTypeId) => {
      const all = []
      for (let page = 1; ; page++) {
        const { data } = await call('GET', `${urls.betting}/api/games?sportTypeId=${sportTypeId}&page=${page}&pageSize=200`)
        all.push(...itemsOf(data))
        if (!data?.hasNextPage) return all
      }
    },
    createGame: async (body) => (await call('POST', `${urls.betting}/api/games`, { body })).data,
    setLine: (periodId, market, body) => call('PUT', `${urls.betting}/api/lines/${periodId}/${market}`, { body }),
  }
}

/**
 * Imports <legacy> (readLegacy's rows) through <client>. Returns what it did, by kind:
 * created, kept (already there) and skipped (with the reason logged).
 */
export async function importLegacy(legacy, client, { password, log = makeLog('legacy-import') }) {
  const loginOptions = { password, createdBy: CREATED_BY, emailDomain: EMAIL_DOMAIN, log }
  const counts = {}
  const count = (kind, outcome) => {
    counts[kind] ??= { created: 0, kept: 0, skipped: 0 }
    counts[kind][outcome] += 1
  }

  // ── Agents: masters before their sub-agents ───────────────────────────────
  const agentsById = new Map() // legacy agent id -> modern agent
  const existingAgents = await client.agents()
  for (const agent of orderAgents(legacy.agents)) {
    if (!agent.active) {
      log(`skipped agent ${agent.loginName}: inactive in the legacy database`)
      count('agents', 'skipped')
      continue
    }
    const hasMaster = agent.masterId !== null && agent.masterId !== undefined && agent.masterId !== agent.id
    const parent = hasMaster ? agentsById.get(agent.masterId) : null
    if (hasMaster && !parent) {
      log(`skipped agent ${agent.loginName}: its master (legacy id ${agent.masterId}) was not imported`)
      count('agents', 'skipped')
      continue
    }
    let modern = existingAgents.find((a) => sameLogin(a.loginName, agent.loginName))
    if (modern) {
      log(`agent ${agent.loginName} exists (accounts id ${modern.id})`)
      if ((modern.parentAgentId ?? null) !== (parent?.id ?? null))
        log(`warning: agent ${agent.loginName} is under accounts agent ${modern.parentAgentId ?? 'none'}, not ${parent?.loginName ?? 'none'} as in the legacy database; left as it is`)
      count('agents', 'kept')
    } else {
      modern = await client.createAgent(agentRequest(agent, parent?.id ?? null, CREATED_BY))
      log(`created ${modern.agentType ?? agentKind(agent.agentType).agentType} agent ${agent.loginName} (accounts id ${modern.id})${parent ? ` under ${parent.loginName}` : ''}`)
      count('agents', 'created')
    }
    agentsById.set(agent.id, modern)
    await client.ensureLogin(
      { loginName: modern.loginName, userType: 'Agent', domainEntityId: modern.id, role: agentKind(agent.agentType).role },
      loginOptions,
    )
  }

  // ── Teasers ────────────────────────────────────────────────────────────────
  const sportIds = new Map((await client.sports()).map((s) => [s.code, s.id]))
  const teasersById = new Map() // legacy teaser id -> modern teaser id
  const existingTeasers = await client.teasers()
  for (const teaser of legacy.teasers) {
    const request = teaserRequest(teaser, sportIds)
    const existing = existingTeasers.find((t) => t.name === request.name)
    if (existing) {
      log(`teaser ${request.name} exists (id ${existing.id})`)
      teasersById.set(teaser.id, existing.id)
      count('teasers', 'kept')
      continue
    }
    if (request.sportRules.length === 0) {
      log(`skipped teaser ${request.name}: none of its sports is a betting-service sport`)
      count('teasers', 'skipped')
      continue
    }
    const { status, data } = await client.createTeaser(request)
    if (status >= 400) {
      log(`skipped teaser ${request.name}: betting-service refused it (${status}: ${JSON.stringify(data?.errors ?? data?.detail ?? data)})`)
      count('teasers', 'skipped')
      continue
    }
    log(`created teaser ${request.name} (id ${data.id}, ${request.minPicks}-${request.maxPicks} legs)`)
    teasersById.set(teaser.id, data.id)
    count('teasers', 'created')
  }

  // ── Players ────────────────────────────────────────────────────────────────
  for (const player of legacy.players) {
    if (!player.active) {
      log(`skipped player ${player.loginName}: inactive in the legacy database`)
      count('players', 'skipped')
      continue
    }
    const agent = agentsById.get(player.agentId)
    if (!agent) {
      log(`skipped player ${player.loginName}: its agent (legacy id ${player.agentId}) was not imported`)
      count('players', 'skipped')
      continue
    }
    let customer = await client.findCustomer(player.loginName)
    const limits = playerLimits(player)
    if (customer) {
      log(`player ${player.loginName} exists (accounts id ${customer.id})`)
      if (customer.agentId !== agent.id)
        log(`warning: player ${player.loginName} is under accounts agent ${customer.agentId}, not ${agent.loginName} as in the legacy database; left as it is`)
      count('players', 'kept')
    } else {
      customer = await client.createCustomer(playerRequest(player, agent.id, CREATED_BY, EMAIL_DOMAIN))
      log(`created player ${player.loginName} under ${agent.loginName} (accounts id ${customer.id}, credit ${limits.creditLimit})`)
      count('players', 'created')
    }
    // The limits follow the legacy row on every run (and parlay legs exist only here).
    await client.setCreditLimits(customer.id, {
      creditLimit: limits.creditLimit, wagerLimit: limits.wagerLimit, hardCreditLimit: limits.hardCreditLimit, updatedBy: CREATED_BY,
    })
    await client.setWagerLimits(customer.id, {
      maxStraightWager: limits.maxStraightWager,
      maxParlayWager: limits.maxParlayWager,
      maxParlayPayout: limits.maxParlayPayout,
      maxTeaserWager: limits.maxTeaserWager,
      maxIfBetWager: limits.maxIfBetWager,
      maxParlayLegs: limits.maxParlayLegs,
      updatedBy: CREATED_BY,
    })
    // The legacy site offers a player only the teasers in its CustTeaser list.
    const teaserIds = player.teaserIds.map((id) => teasersById.get(id)).filter((id) => id !== undefined)
    await client.setCustomerTeasers(customer.id, teaserIds)
    await client.ensureLogin(
      { loginName: customer.loginName, userType: 'Customer', domainEntityId: customer.id, role: 'CustomerWeb' },
      loginOptions,
    )
  }

  // ── Games and lines ────────────────────────────────────────────────────────
  const gamesBySport = new Map()
  for (const row of legacy.games) {
    const game = gameFromLegacy(row)
    const sportTypeId = game.sport ? sportIds.get(game.sport) : undefined
    const label = `${row.sportSubType} ${game.awayTeam} @ ${game.homeTeam}`
    if (!sportTypeId) {
      log(`skipped game ${row.gameNum} ${label}: no betting-service sport for ${row.sportType}/${row.sportSubType}`)
      count('games', 'skipped')
      continue
    }
    if (!gamesBySport.has(sportTypeId)) gamesBySport.set(sportTypeId, await client.games(sportTypeId))
    let modern = gamesBySport.get(sportTypeId).find(
      (g) => g.homeTeam === game.homeTeam && g.awayTeam === game.awayTeam && utcMillis(g.gameDate) === utcMillis(game.gameDate),
    )
    if (modern) {
      log(`game ${row.gameNum} ${label} exists (id ${modern.id})`)
      count('games', 'kept')
    } else {
      modern = await client.createGame({
        sportTypeId,
        homeTeam: game.homeTeam,
        awayTeam: game.awayTeam,
        gameDate: game.gameDate,
        ...(game.rotationNumber ? { rotationNumber: game.rotationNumber } : {}),
        periods: [{ periodDescription: 'Game', periodNumber: 0 }],
      })
      log(`created game ${row.gameNum} ${label} at ${game.gameDate} (id ${modern.id})`)
      count('games', 'created')
    }
    const period = modern.periods?.[0]
    if (!period) throw new Error(`game ${modern.id} has no period for the lines`)
    if (game.spread) await client.setLine(period.id, 'spread', game.spread)
    if (game.total) await client.setLine(period.id, 'total', game.total)
    if (game.moneyLine) await client.setLine(period.id, 'moneyline', game.moneyLine)
  }

  return counts
}

async function main() {
  const log = makeLog('legacy-import')
  const password = process.env.IMPORT_PASSWORD ?? 'P@ssw0rd!'
  const settings = legacySettings()
  const legacy = readLegacy(settings)
  log(`read ${settings.database} in ${settings.container}: ${legacy.agents.length} agents, ${legacy.players.length} players, `
    + `${legacy.games.length} active games, ${legacy.teasers.length} teasers`)

  await waitForServices(['auth', 'accounts', 'betting'])
  const client = serviceClient(await loginAdmin())
  const counts = await importLegacy(legacy, client, { password, log })
  for (const [kind, c] of Object.entries(counts)) log(`${kind}: ${c.created} created, ${c.kept} already there, ${c.skipped} skipped`)
  log(`done: every imported agent and player logs in with the import password`)
}

// Run only when executed directly (the unit tests import the functions).
if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  main().catch((err) => {
    console.error(`[legacy-import] FAILED: ${err.message}`)
    process.exit(1)
  })
}
