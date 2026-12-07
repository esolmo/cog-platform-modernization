// Unit tests for the demo data (node --test scripts/). The seed against a real stack runs
// in the E2E workflow ("Demo seed").
import { test } from 'node:test'
import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { resolve } from 'node:path'
import { GAMES, MASTER_AGENT, PLAYERS, STAFF, SUB_AGENTS, gameDate } from './seed-demo.mjs'
import { repoRoot } from '../lib/seed-client.mjs'

test('a master agent with two sub-agents, within its credit limit', () => {
  assert.equal(SUB_AGENTS.length, 2)
  for (const sub of SUB_AGENTS) assert.ok(sub.creditLimitMax <= MASTER_AGENT.creditLimitMax)
})

test('ten players, five under each sub-agent', () => {
  assert.equal(PLAYERS.length, 10)
  for (const sub of SUB_AGENTS) assert.equal(PLAYERS.filter((p) => p.subAgent === sub.loginName).length, 5)
  for (const p of PLAYERS) assert.ok(p.wagerLimit > 0 && p.wagerLimit <= p.creditLimit)
})

test('every login name is unique', () => {
  const names = [MASTER_AGENT, ...SUB_AGENTS, ...PLAYERS, ...STAFF].map((x) => x.loginName)
  assert.equal(new Set(names).size, names.length)
})

test('one staff login for every staff role auth-service defines', () => {
  const migration = readFileSync(resolve(repoRoot, 'auth-service/src/Migrations/20261206090000_StaffRoles.cs'), 'utf8')
  const staffRoles = [...migration.matchAll(/^\s*\("(\w+)", "/gm)].map((m) => m[1])
  assert.ok(staffRoles.length >= 7, 'the StaffRoles migration lists its roles')
  const seeded = new Set(STAFF.map((s) => s.role))
  for (const role of [...staffRoles, 'Admin', 'LinesManager', 'ReportsViewer', 'LotteryManager']) {
    assert.ok(seeded.has(role), `no demo login for ${role}`)
  }
})

test('games cover several sports, all of them seeded sport types', () => {
  const sportTypes = readFileSync(resolve(repoRoot, 'database/seed/06_betting_sport_types.sql'), 'utf8')
  const codes = new Set([...sportTypes.matchAll(/\[Code\] = '(\w+)'/g)].map((m) => m[1]))
  const sports = new Set(GAMES.map((g) => g.sport))
  assert.ok(sports.size >= 6)
  for (const sport of sports) assert.ok(codes.has(sport), `${sport} is not in 06_betting_sport_types.sql`)
})

test('every game offers a moneyline, and spreads and totals sit on half or whole points', () => {
  for (const g of GAMES) {
    assert.equal(g.ml?.length, 2, `${g.away} @ ${g.home}`)
    for (const price of g.ml) assert.ok(Math.abs(price) >= 100, `${g.away} @ ${g.home}: ${price}`)
    for (const points of [g.spread, g.total].filter((v) => v !== undefined)) assert.ok(Number.isInteger(points * 2), `${g.away} @ ${g.home}: ${points}`)
  }
})

test('games start in the future, on the given UTC day and hour', () => {
  const now = new Date('2026-12-06T22:30:00Z')
  assert.equal(gameDate({ daysAhead: 1, hourUtc: 0 }, now), '2026-12-07T00:00:00.000Z')
  assert.equal(gameDate({ daysAhead: 3, hourUtc: 18 }, now), '2026-12-09T18:00:00.000Z')
  for (const g of GAMES) assert.ok(new Date(gameDate(g, now)) > now, `${g.away} @ ${g.home}`)
})
