#!/usr/bin/env node
// =============================================================================
// E2E fixture seeder (DEV / CI ONLY)
//
// Creates the data every Playwright suite under *-ui/e2e assumes exists:
//
//   admin / Admin123!       auth-service    (comes from an EF migration; verified here)
//   agent1 / P@ssw0rd!      MasterAgent     accounts-service + auth-service
//   seedcust1 / P@ssw0rd!   Customer        accounts-service + auth-service
//   lotterymgr1 / P@ssw0rd! LotteryManager  auth-service (lottery-ui results screen)
//                                           (CustomerWeb role, domain_id = accounts customer id)
//   Cowboys @ Eagles        NFL game        betting-service, spread -3.5 / -110
//   Pick 3 / Pick 4         lottery games   + 7 days of drawings (database/seed/04_lottery_games.sql)
//   COGDB stand-in          reports-service (database/seed/e2e/01_reports_legacy_compat.sql)
//
// Cross-service rows go through the services' own APIs, so password hashing,
// provisioning and id mapping all happen exactly as in production. Only data that
// has no API (lottery drawings, reports' legacy COGDB) is written with SQL.
//
// Prerequisites: SQL Server + Redis running, and auth/accounts/betting/lottery
// services started in Development mode (each applies its own EF migrations on
// startup). The script waits for them.
//
// Idempotent: safe to re-run against an already-seeded stack.
//
// Usage:  node scripts/e2e/seed.mjs
//
// Output: in GitHub Actions, writes E2E_CUSTOMER_ID (seedcust1's accounts-service id)
// to $GITHUB_ENV for the betting-ui suite; elsewhere it prints the value.
//
// Environment overrides:
//   AUTH_URL / ACCOUNTS_URL / BETTING_URL / LOTTERY_URL   service base URLs
//   SQLCMD   command that runs T-SQL read from stdin. Default:
//            docker exec -i cog-sql /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P <SA_PASSWORD> -C -b
//   SQL_CONTAINER (default cog-sql), SA_PASSWORD (default YourStrong!Passw0rd)
//   SKIP_SQL=1  skip the SQL steps (API fixtures only)
// =============================================================================

import { appendFileSync } from 'node:fs'
import { api, findAuthUser, itemsOf, login, loginAdmin, makeLog, runSqlFile, urls, waitForServices } from '../lib/seed-client.mjs'

const E2E_PASSWORD = 'P@ssw0rd!'
const AGENT_LOGIN = 'agent1'
const CUSTOMER_LOGIN = 'seedcust1'
const CUSTOMER_CREDIT_LIMIT = 1000
const LOTTERY_MANAGER_LOGIN = 'lotterymgr1'

const log = makeLog('seed')

// ─── Fixtures ────────────────────────────────────────────────────────────────

async function seedAgent(adminToken) {
  const { data: agents } = await api('GET', `${urls.accounts}/api/agents`, { token: adminToken })
  let agent = itemsOf(agents).find((a) => a.loginName === AGENT_LOGIN)
  let temporaryPassword = null

  if (agent) {
    log(`agent ${AGENT_LOGIN} already exists in accounts-service (id ${agent.id})`)
  } else {
    // accounts-service provisions the auth-service login itself; betting-service reads the
    // agent from accounts-service's directory (finding #20, phase 3).
    const { data } = await api('POST', `${urls.accounts}/api/agents`, {
      token: adminToken,
      body: {
        loginName: AGENT_LOGIN,
        name: 'E2E Test Agent',
        agentType: 'Master',
        creditLimitMax: 100000,
        wagerLimitMax: 10000,
        createdBy: 'e2e-seed',
      },
    })
    agent = data
    temporaryPassword = data.temporaryPassword ?? null
    log(`created agent ${AGENT_LOGIN} (accounts id ${agent.id})`)
  }

  // Make sure the auth-service login exists and uses the well-known E2E password.
  let authUser = await findAuthUser(adminToken, AGENT_LOGIN)
  if (!authUser) {
    const { data } = await api('POST', `${urls.auth}/api/users`, {
      token: adminToken,
      body: {
        loginName: AGENT_LOGIN,
        password: E2E_PASSWORD,
        email: 'agent1@cog.local',
        userType: 'Agent',
        domainEntityId: agent.id,
        roleNames: ['MasterAgent'],
        createdBy: 'e2e-seed',
      },
    })
    log(`created auth login for ${AGENT_LOGIN} (auth id ${data.id})`)
  } else if (!(await login(AGENT_LOGIN, E2E_PASSWORD))) {
    if (!temporaryPassword) {
      throw new Error(`${AGENT_LOGIN} exists in auth-service with an unknown password - reset it or drop the dev databases`)
    }
    await api('PUT', `${urls.auth}/api/users/${authUser.id}/password`, {
      token: adminToken,
      body: { currentPassword: temporaryPassword, newPassword: E2E_PASSWORD },
    })
    log(`set ${AGENT_LOGIN} password to the E2E default`)
  }
  return agent
}

async function seedCustomer(adminToken, agent) {
  const { data } = await api('GET', `${urls.accounts}/api/customers?search=${CUSTOMER_LOGIN}&pageSize=100`, { token: adminToken })
  let customer = itemsOf(data).find((c) => c.loginName === CUSTOMER_LOGIN)

  if (customer) {
    log(`customer ${CUSTOMER_LOGIN} already exists in accounts-service (id ${customer.id})`)
  } else {
    const res = await api('POST', `${urls.accounts}/api/customers`, {
      token: adminToken,
      body: {
        loginName: CUSTOMER_LOGIN,
        agentId: agent.id,
        email: 'seedcust1@cog.local',
        creditLimit: CUSTOMER_CREDIT_LIMIT,
        wagerLimit: 500,
        maxStraightWager: 500,
        maxParlayWager: 200,
        maxParlayPayout: 5000,
        maxTeaserWager: 200,
        maxIfBetWager: 200,
        hardCreditLimit: CUSTOMER_CREDIT_LIMIT,
        createdBy: 'e2e-seed',
      },
    })
    customer = res.data
    log(`created customer ${CUSTOMER_LOGIN} (accounts id ${customer.id})`)
  }

  // Customer web login (used by lottery-ui): domain_id must be the accounts customer id.
  const authUser = await findAuthUser(adminToken, CUSTOMER_LOGIN)
  if (authUser) {
    log(`auth login for ${CUSTOMER_LOGIN} already exists`)
  } else {
    await api('POST', `${urls.auth}/api/users`, {
      token: adminToken,
      body: {
        loginName: CUSTOMER_LOGIN,
        password: E2E_PASSWORD,
        email: 'seedcust1@cog.local',
        userType: 'Customer',
        domainEntityId: customer.id,
        roleNames: ['CustomerWeb'],
        createdBy: 'e2e-seed',
      },
    })
    log(`created auth login for ${CUSTOMER_LOGIN}`)
  }
  if (!(await login(CUSTOMER_LOGIN, E2E_PASSWORD))) {
    throw new Error(`${CUSTOMER_LOGIN} cannot log in with the E2E password`)
  }
  return customer
}

/** A staff login (auth-service only) with the given role and the E2E password. */
async function seedStaffUser(adminToken, loginName, roleName) {
  if (await findAuthUser(adminToken, loginName)) {
    log(`auth login for ${loginName} already exists`)
  } else {
    await api('POST', `${urls.auth}/api/users`, {
      token: adminToken,
      body: {
        loginName,
        password: E2E_PASSWORD,
        email: `${loginName}@cog.local`,
        userType: 'Employee',
        roleNames: [roleName],
        createdBy: 'e2e-seed',
      },
    })
    log(`created ${roleName} login ${loginName}`)
  }
  if (!(await login(loginName, E2E_PASSWORD))) {
    throw new Error(`${loginName} cannot log in with the E2E password`)
  }
}

async function seedGame(adminToken) {
  const { data: sports } = await api('GET', `${urls.betting}/api/games/sports`, { token: adminToken })
  const nfl = itemsOf(sports).find((s) => s.code === 'NFL' || s.name === 'NFL')
  if (!nfl) throw new Error('NFL sport type missing in betting-service - was 06_betting_sport_types.sql applied?')

  const { data: games } = await api('GET', `${urls.betting}/api/games?sportTypeId=${nfl.id}&pageSize=200`, { token: adminToken })
  let game = itemsOf(games).find(
    (g) => g.homeTeam === 'Eagles' && g.awayTeam === 'Cowboys' && new Date(g.gameDate) > new Date(),
  )

  if (game) {
    log(`game Cowboys @ Eagles already exists (id ${game.id})`)
  } else {
    const gameDate = new Date(Date.now() + 7 * 24 * 3600 * 1000)
    gameDate.setUTCHours(20, 0, 0, 0)
    const res = await api('POST', `${urls.betting}/api/games`, {
      token: adminToken,
      body: {
        sportTypeId: nfl.id,
        homeTeam: 'Eagles',
        awayTeam: 'Cowboys',
        gameDate: gameDate.toISOString(),
        rotationNumber: '101',
        periods: [{ periodDescription: 'Game', periodNumber: 0 }],
      },
    })
    game = res.data
    log(`created game Cowboys @ Eagles (id ${game.id})`)
  }

  const period = game.periods?.[0]
  if (!period) throw new Error(`game ${game.id} has no periods`)
  if (period.lines?.offeringSpread) {
    log('spread line already set')
  } else {
    await api('PUT', `${urls.betting}/api/lines/${period.id}/spread`, {
      token: adminToken,
      body: { spread: -3.5, juice: -110 },
    })
    log(`set spread -3.5 / -110 on period ${period.id}`)
  }
}

// ─── Main ────────────────────────────────────────────────────────────────────

async function main() {
  await waitForServices()

  if (!process.env.SKIP_SQL) {
    // Tables are created by each service's EF migrations at startup; these add data.
    runSqlFile('database/seed/06_betting_sport_types.sql')
    runSqlFile('database/seed/04_lottery_games.sql', 'CogLottery')
    runSqlFile('database/seed/e2e/01_reports_legacy_compat.sql')
    runSqlFile('database/seed/e2e/02_lottery_held_drawing.sql', 'CogLottery')
  }

  const adminToken = await loginAdmin()
  log('admin login ok')

  const agent = await seedAgent(adminToken)
  const customer = await seedCustomer(adminToken, agent)
  await seedGame(adminToken)
  await seedStaffUser(adminToken, LOTTERY_MANAGER_LOGIN, 'LotteryManager')

  // betting-service keys wagers by accounts-service customer id (finding #20, phase 2):
  // the betting-ui suite must use this id, not a guessed one.
  if (process.env.GITHUB_ENV) {
    appendFileSync(process.env.GITHUB_ENV, `E2E_CUSTOMER_ID=${customer.id}
`)
    log(`exported E2E_CUSTOMER_ID=${customer.id}`)
  } else {
    log(`set E2E_CUSTOMER_ID=${customer.id} before running the betting-ui E2E suite`)
  }

  log('done')
}

main().catch((err) => {
  console.error(`[seed] FAILED: ${err.message}`)
  process.exit(1)
})
