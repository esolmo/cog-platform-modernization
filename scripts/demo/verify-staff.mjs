// =============================================================================
// Signs in as each demo staff login (scripts/demo/seed-demo.mjs STAFF) and checks what each
// service lets it do, by the permissions auth-service gives its role.
//
//   node scripts/demo/verify-staff.mjs                              (dev ports, as in CI)
//   node --env-file=demo/urls.env scripts/demo/verify-staff.mjs     (the docker-compose demo)
//
// Nothing is written. A call the role may make targets a game, period or customer that does
// not exist, or sends an invalid body, so it answers 400/404/422 instead of changing the data;
// a call it may not make answers 403 (authorization runs before any of that).
// URLs: AUTH_URL, ACCOUNTS_URL, BETTING_URL, LOTTERY_URL (scripts/lib/seed-client.mjs) and
// REPORTS_URL (default http://localhost:5070). DEMO_PASSWORD as for the seed.
// DEV / CI / DEMO ONLY.
// =============================================================================

import { resolve } from 'node:path'
import { fileURLToPath } from 'node:url'
import { api, makeLog, urls } from '../lib/seed-client.mjs'
import { MASTER_AGENT, STAFF } from './seed-demo.mjs'

const log = makeLog('staff')
const PASSWORD = process.env.DEMO_PASSWORD ?? 'P@ssw0rd!'
const reportsUrl = process.env.REPORTS_URL ?? 'http://localhost:5070'

/** Ids nothing uses: an allowed call on them is a 404, never a change. */
const MISSING = 999_999

/**
 * One check: [label, method, path(ctx), body, expect]. expect is 'allow' (any answer but
 * 401/403), 'deny' (403) or an exact status. ctx.agentId is the demo master agent.
 */
const call = {
  listPlayers:     ['accounts: list players', 'GET', () => `${urls.accounts}/api/customers`],
  createPlayer:    ['accounts: create player', 'POST', () => `${urls.accounts}/api/customers`, {}],
  deposit:         ['accounts: cash deposit', 'POST', () => `${urls.accounts}/api/transactions`,
                    { customerId: MISSING, code: 'Credit', type: 'Cash', amount: 1 }],
  adjustment:      ['accounts: credit adjustment', 'POST', () => `${urls.accounts}/api/transactions`,
                    { customerId: MISSING, code: 'Credit', type: 'CreditAdjustment', amount: 1 }],
  listAgents:      ['accounts: list agents', 'GET', () => `${urls.accounts}/api/agents`],
  createAgent:     ['accounts: create agent', 'POST', () => `${urls.accounts}/api/agents`, {}],
  reviewWagers:    ['betting: review pending wagers', 'GET', (c) => `${urls.betting}/api/wagers/pending?agentId=${c.agentId}`],
  lookUpPlayer:    ['betting: look up player01', 'GET', () => `${urls.betting}/api/customers/lookup?login=player01`],
  setSpread:       ['betting: set spread', 'PUT', () => `${urls.betting}/api/lines/${MISSING}/spread`, { spread: -1.5, juice: -110 }],
  shade:           ['betting: shade an agent', 'POST', () => `${urls.betting}/api/lines/${MISSING}/shade`, {}],
  createGame:      ['betting: create game', 'POST', () => `${urls.betting}/api/games`, {}],
  gradeGame:       ['betting: grade game', 'POST', () => `${urls.betting}/api/games/${MISSING}/grade`, {}],
  reports:         ['reports: package tracker', 'GET', () => `${reportsUrl}/api/reports/packages`],
  lotteryResults:  ['lottery: drawing results', 'GET', () => `${urls.lottery}/api/lottery/drawings/results`],
  lotteryPrizes:   ['lottery: prizes', 'GET', () => `${urls.lottery}/api/lottery/games/prizes`],
}

const expect = (expected) => (...names) => names.map((n) => {
  const [label, method, path, body] = call[n]
  return [label, method, path, body, expected]
})
const allow = expect('allow')
const deny = expect('deny')

/** What each staff role may and may not do (demo README, "What the staff roles can do"). */
export const CHECKS = {
  Admin: allow('createPlayer', 'createAgent', 'setSpread', 'createGame', 'gradeGame', 'reports', 'lotteryResults'),
  SuperAdmin: [
    ...allow('createPlayer', 'createAgent', 'setSpread', 'gradeGame', 'reviewWagers', 'reports', 'lotteryResults', 'lotteryPrizes'),
    ...deny('createGame'),
  ],
  Supervisor: [
    ...allow('listPlayers', 'listAgents', 'reviewWagers', 'reports'),
    ...deny('createPlayer', 'deposit', 'setSpread', 'lotteryResults'),
  ],
  LinesManager: [
    ...allow('createGame', 'setSpread', 'shade', 'gradeGame', 'reports'),
    ...deny('listPlayers', 'lotteryResults'),
  ],
  LinesMaker: [
    ...allow('setSpread', 'shade', 'reviewWagers'),
    ...deny('createGame', 'gradeGame', 'listPlayers', 'reports'),
  ],
  TicketWriter: [
    ...allow('reviewWagers', 'listPlayers'),
    ['betting: look up player01', 'GET', call.lookUpPlayer[2], undefined, 200],
    ...deny('setSpread', 'createPlayer', 'deposit', 'reports'),
  ],
  AgentManager: [
    ...allow('listPlayers', 'createPlayer', 'deposit', 'adjustment', 'listAgents', 'createAgent', 'reviewWagers'),
    ...deny('setSpread', 'reports'),
  ],
  Cashier: [
    ...allow('listPlayers', 'deposit'),
    ...deny('adjustment', 'createPlayer', 'listAgents', 'reviewWagers', 'reports'),
  ],
  ReportsViewer: [...allow('reports'), ...deny('listPlayers', 'setSpread', 'lotteryResults')],
  LotteryManager: [...allow('lotteryResults', 'lotteryPrizes'), ...deny('reports', 'setSpread')],
  ReadOnly: [
    ...allow('listPlayers', 'listAgents', 'reviewWagers', 'reports'),
    ...deny('createPlayer', 'deposit', 'setSpread', 'shade', 'lotteryResults'),
  ],
}

/** True when the status meets the expectation. */
export function meets(status, expected) {
  if (typeof expected === 'number') return status === expected
  const refused = status === 401 || status === 403
  return expected === 'deny' ? status === 403 : !refused
}

async function signIn(loginName) {
  const { status, data } = await api('POST', `${urls.auth}/api/auth/login`, {
    body: { loginName, password: PASSWORD },
    allow: [400, 401],
  })
  if (status !== 200) throw new Error(`${loginName} could not sign in (${status}); has the demo seed run?`)
  return data
}

async function main() {
  const master = await signIn(MASTER_AGENT.loginName)
  const ctx = { agentId: master.domainEntityId }
  let failures = 0
  let total = 0

  for (const { loginName, role } of STAFF) {
    const session = await signIn(loginName)
    log(`${loginName} (${role}; ${(session.permissions ?? []).length} permissions)`)
    for (const [label, method, path, body, expected] of CHECKS[role] ?? []) {
      const { status } = await api(method, path(ctx), { token: session.accessToken, body, allow: [400, 401, 403, 404, 409, 422] })
      const ok = meets(status, expected)
      total++
      if (!ok) failures++
      log(`  ${ok ? 'ok  ' : 'FAIL'} ${label}: ${status} (expected ${expected})`)
    }
  }

  log(`${total - failures}/${total} checks passed`)
  if (failures) process.exit(1)
}

// Run only when executed directly (the unit tests import the checks).
if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  main().catch((err) => {
    console.error(`[staff] FAILED: ${err.message}`)
    process.exit(1)
  })
}
