// Unit tests for the legacy import against a fake of the modern services (node --test scripts/).
import { test } from 'node:test'
import assert from 'node:assert/strict'
import { importLegacy, utcMillis } from './import-legacy.mjs'

const SPORTS = [{ id: 1, code: 'NFL' }, { id: 3, code: 'NBA' }]

/** The modern services in memory: what the import created, and every login it set up. */
function fakeServices({ refuseTeaser = false } = {}) {
  const state = { agents: [], customers: [], teasers: [], games: [], logins: new Map(), lines: [], limits: new Map(), customerTeasers: new Map() }
  let nextId = 100
  return {
    state,
    agents: async () => state.agents,
    createAgent: async (body) => {
      const agent = { id: nextId++, ...body }
      state.agents.push(agent)
      return agent
    },
    findCustomer: async (login) => state.customers.find((c) => c.loginName.toLowerCase() === login.toLowerCase()) ?? null,
    createCustomer: async (body) => {
      const customer = { id: nextId++, ...body }
      state.customers.push(customer)
      return customer
    },
    setCreditLimits: async (id, body) => state.limits.set(`${id}:credit`, body),
    setWagerLimits: async (id, body) => state.limits.set(`${id}:wager`, body),
    ensureLogin: async (spec, options) => state.logins.set(spec.loginName, { ...spec, password: options.password }),
    sports: async () => SPORTS,
    teasers: async () => state.teasers,
    createTeaser: async (body) => {
      if (refuseTeaser) return { status: 400, data: { errors: { PayCard: ['The pay card must price every number of legs'] } } }
      const teaser = { id: nextId++, ...body }
      state.teasers.push(teaser)
      return { status: 201, data: teaser }
    },
    setCustomerTeasers: async (id, ids) => state.customerTeasers.set(id, ids),
    // betting-service answers game times without an offset (UTC).
    games: async (sportTypeId) => state.games.filter((g) => g.sportTypeId === sportTypeId).map((g) => ({ ...g, gameDate: g.gameDate.replace(/\.000Z$/, '') })),
    createGame: async (body) => {
      const id = nextId++
      const game = { id, ...body, periods: [{ id, periodNumber: 0 }] }
      state.games.push(game)
      return game
    },
    setLine: async (periodId, market, body) => state.lines.push({ periodId, market, body }),
  }
}

const LEGACY = {
  agents: [
    { id: 3, loginName: 'DEMOAG1', agentType: 'A', masterId: 1, creditLimitMax: 0, wagerLimitMax: 0, active: true },
    { id: 1, loginName: 'DEMOAGENT', agentType: 'M', masterId: null, nameFirst: 'Demo', nameLast: 'Agent', creditLimitMax: 0, wagerLimitMax: 0, active: true },
    { id: 7, loginName: 'OLDAGENT', agentType: 'A', masterId: 1, active: false },
    { id: 8, loginName: 'ORPHAN', agentType: 'A', masterId: 7, active: true },
  ],
  players: [
    { id: 2, loginName: 'DEMO', agentId: 1, active: true, creditLimitCents: 500000, wagerLimitCents: 0, parlayMaxBetCents: 20000,
      parlayMaxPayoutCents: 1000000, teaserMaxBetCents: 20000, maxParlayLegs: 6, profileMaxInternetWager: 500, teaserIds: [11, 12, 99] },
    { id: 5, loginName: 'DEMO101', agentId: 3, active: true, creditLimitCents: 100000, teaserIds: [] },
    { id: 6, loginName: 'GONE', agentId: 3, active: false, teaserIds: [] },
    { id: 9, loginName: 'LOST', agentId: 7, active: true, teaserIds: [] },
  ],
  teasers: [
    { id: 11, name: '6 Pt Football', ties: 0, minPicks: 2, maxPicks: 2, sportRules: [{ sportType: 'Football', sportSubType: 'NFL', wagerType: 'S', points: 6, allow: true }],
      payCard: [{ gamesPicked: 2, gamesWon: 2, moneyLine: 10, toBase: 11 }] },
    { id: 12, name: 'Cricket Special', ties: 0, minPicks: 2, maxPicks: 2, sportRules: [{ sportType: 'Cricket', sportSubType: 'IPL', wagerType: 'S', points: 6, allow: true }],
      payCard: [] },
  ],
  games: [
    { gameNum: 900031, sportType: 'Football', sportSubType: 'NFL', team1: 'Buffalo Bills', team2: 'Miami Dolphins', team1RotNum: 301,
      gameDateUtc: '2026-12-13T18:00:00Z', favoredTeamId: 'Buffalo Bills', spread: -3, spreadAdj1: -110, spreadAdj2: -110,
      totalPoints: 47.5, ttlPtsAdj1: -110, ttlPtsAdj2: -110, moneyLine1: -165, moneyLine2: 140 },
    { gameNum: 900050, sportType: 'Basketball', sportSubType: 'NBA', team1: 'Celtics', team2: 'Knicks', team1RotNum: null,
      gameDateUtc: '2026-12-13T00:30:00Z', favoredTeamId: null, spread: null, totalPoints: null, moneyLine1: null, moneyLine2: null },
    { gameNum: 900060, sportType: 'Cricket', sportSubType: 'IPL', team1: 'A', team2: 'B', gameDateUtc: '2026-12-13T00:30:00Z' },
  ],
}

const quiet = () => {}

test('imports the active agents (masters first), players, teasers and games, with logins on the import password', async () => {
  const services = fakeServices()
  const lines = []
  const counts = await importLegacy(LEGACY, services, { password: 'P@ss!', log: (l) => lines.push(l) })

  assert.deepEqual(counts, {
    agents: { created: 2, kept: 0, skipped: 2 },
    teasers: { created: 1, kept: 0, skipped: 1 },
    players: { created: 2, kept: 0, skipped: 2 },
    games: { created: 2, kept: 0, skipped: 1 },
  })
  const { state } = services
  const [master, agent] = state.agents
  assert.equal(master.loginName, 'DEMOAGENT')
  assert.equal(master.agentType, 'Master')
  assert.equal(agent.parentAgentId, master.id)
  assert.equal(agent.agentType, 'Agent')
  assert.ok(lines.some((l) => /skipped agent OLDAGENT: inactive/.test(l)))
  assert.ok(lines.some((l) => /skipped agent ORPHAN: its master \(legacy id 7\) was not imported/.test(l)))
  assert.ok(lines.some((l) => /skipped player GONE: inactive/.test(l)))
  assert.ok(lines.some((l) => /skipped player LOST: its agent \(legacy id 7\)/.test(l)))
  assert.ok(lines.some((l) => /skipped teaser Cricket Special: none of its sports/.test(l)))
  assert.ok(lines.some((l) => /skipped game 900060 IPL A @ B: no betting-service sport/.test(l)))

  assert.deepEqual([...state.logins.values()].map((l) => [l.loginName, l.role, l.userType, l.password]), [
    ['DEMOAGENT', 'MasterAgent', 'Agent', 'P@ss!'],
    ['DEMOAG1', 'Agent', 'Agent', 'P@ss!'],
    ['DEMO', 'CustomerWeb', 'Customer', 'P@ss!'],
    ['DEMO101', 'CustomerWeb', 'Customer', 'P@ss!'],
  ])

  const demo = state.customers.find((c) => c.loginName === 'DEMO')
  assert.equal(demo.agentId, master.id)
  assert.equal(demo.creditLimit, 5000)
  assert.deepEqual(state.limits.get(`${demo.id}:wager`), {
    maxStraightWager: 500, maxParlayWager: 200, maxParlayPayout: 10000, maxTeaserWager: 200, maxIfBetWager: 500, maxParlayLegs: 6, updatedBy: 'legacy-import',
  })
  assert.deepEqual(state.limits.get(`${demo.id}:credit`), { creditLimit: 5000, wagerLimit: 500, hardCreditLimit: 5000, updatedBy: 'legacy-import' })
  // Only the imported teasers: the cricket one and an unknown id fall away.
  assert.deepEqual(state.customerTeasers.get(demo.id), [state.teasers[0].id])
  const demo101 = state.customers.find((c) => c.loginName === 'DEMO101')
  assert.deepEqual(state.customerTeasers.get(demo101.id), [])

  const [nfl, nba] = state.games
  assert.deepEqual([nfl.sportTypeId, nfl.awayTeam, nfl.homeTeam, nfl.gameDate, nfl.rotationNumber], [1, 'Buffalo Bills', 'Miami Dolphins', '2026-12-13T18:00:00.000Z', '301'])
  assert.equal('rotationNumber' in nba, false)
  assert.deepEqual(state.lines.map((l) => [l.periodId, l.market]), [[nfl.id, 'spread'], [nfl.id, 'total'], [nfl.id, 'moneyline']])
  assert.deepEqual(state.lines[0].body, { spread: 3, juice: -110 })
})

test('a second run creates nothing: every row is found by login, name or teams and start', async () => {
  const services = fakeServices()
  await importLegacy(LEGACY, services, { password: 'P@ss!', log: quiet })
  const lines = []
  const counts = await importLegacy(LEGACY, services, { password: 'P@ss!', log: (l) => lines.push(l) })

  assert.deepEqual(counts, {
    agents: { created: 0, kept: 2, skipped: 2 },
    teasers: { created: 0, kept: 1, skipped: 1 },
    players: { created: 0, kept: 2, skipped: 2 },
    games: { created: 0, kept: 2, skipped: 1 },
  })
  assert.equal(lines.filter((l) => /^created /.test(l)).length, 0)
  assert.equal(services.state.games.length, 2)
  // The lines are set again, so they follow the legacy database.
  assert.equal(services.state.lines.length, 6)
})

test('a teaser betting-service refuses is reported and left out of the players\' lists', async () => {
  const services = fakeServices({ refuseTeaser: true })
  const lines = []
  const counts = await importLegacy(LEGACY, services, { password: 'P@ss!', log: (l) => lines.push(l) })

  assert.deepEqual(counts.teasers, { created: 0, kept: 0, skipped: 2 })
  assert.ok(lines.some((l) => /skipped teaser 6 Pt Football: betting-service refused it \(400: .*pay card/.test(l)))
  const demo = services.state.customers.find((c) => c.loginName === 'DEMO')
  assert.deepEqual(services.state.customerTeasers.get(demo.id), [])
})

test('an account already under another agent is kept where it is, with a warning', async () => {
  const services = fakeServices()
  services.state.agents.push({ id: 1, loginName: 'demoag1', parentAgentId: 55 })
  services.state.customers.push({ id: 2, loginName: 'demo', agentId: 1 })
  const lines = []
  await importLegacy(LEGACY, services, { password: 'x', log: (l) => lines.push(l) })

  assert.ok(lines.some((l) => /warning: agent DEMOAG1 is under accounts agent 55, not DEMOAGENT/.test(l)))
  assert.ok(lines.some((l) => /warning: player DEMO is under accounts agent 1, not DEMOAGENT/.test(l)))
  assert.equal(services.state.customers.find((c) => c.id === 2).agentId, 1)
})

test('a game without a period cannot take its lines', async () => {
  const services = fakeServices()
  services.createGame = async (body) => ({ id: 1, ...body, periods: [] })
  await assert.rejects(importLegacy({ ...LEGACY, games: [LEGACY.games[0]] }, services, { password: 'x', log: quiet }), /game 1 has no period/)
})

test('a service time without an offset is UTC', () => {
  assert.equal(utcMillis('2026-12-13T18:00:00'), Date.UTC(2026, 11, 13, 18))
  assert.equal(utcMillis('2026-12-13T18:00:00Z'), Date.UTC(2026, 11, 13, 18))
  assert.equal(utcMillis('2026-12-13T13:00:00-05:00'), Date.UTC(2026, 11, 13, 18))
})
