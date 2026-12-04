#!/usr/bin/env node
// =============================================================================
// Starts the backend services the Playwright E2E suites talk to, in Development
// mode, each on its standard dev port. Each service applies its own EF Core
// migrations on startup. Logs go to .e2e-logs/<service>.log.
//
// Runs in the foreground until Ctrl+C (all child services are stopped with it).
// In CI, run it in the background and poll the ports (see seed.mjs).
//
// Usage:  node scripts/e2e/start-services.mjs [service ...]
//         (default: auth accounts admin alerts betting lottery reports)
//
// Environment:
//   SQL_SERVER    host,port of SQL Server     (default: use each appsettings.Development.json)
//   SA_PASSWORD   sa password for SQL_SERVER  (default YourStrong!Passw0rd)
//   REDIS         Redis connection string     (default: appsettings value, localhost:6379)
//   BUILD=0       pass --no-build to dotnet run (after a prior dotnet build)
// =============================================================================

import { spawn } from 'node:child_process'
import { createWriteStream, mkdirSync } from 'node:fs'
import { dirname, join, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'

const repoRoot = resolve(dirname(fileURLToPath(import.meta.url)), '..', '..')

const SERVICES = {
  auth: { port: 5010, database: 'COGDB_Auth' },
  accounts: { port: 5020, database: 'CogAccounts' },
  admin: { port: 5030, database: 'COGDB_Admin' },
  alerts: { port: 5040, database: 'COGDB_Alerts' },
  betting: { port: 5050, database: 'COGDB_Betting' },
  lottery: { port: 5060, database: 'CogLottery' },
  reports: { port: 5070, database: 'COGDB' },
  casino: { port: 5080, database: 'COGDB_Casino' },
}

const requested = process.argv.slice(2)
const names = requested.length ? requested : ['auth', 'accounts', 'admin', 'alerts', 'betting', 'lottery', 'reports']
for (const n of names) if (!SERVICES[n]) throw new Error(`unknown service '${n}'`)

const logDir = join(repoRoot, '.e2e-logs')
mkdirSync(logDir, { recursive: true })

const children = []

for (const name of names) {
  const { port, database } = SERVICES[name]
  const env = {
    ...process.env,
    ASPNETCORE_ENVIRONMENT: 'Development',
    ASPNETCORE_URLS: `http://localhost:${port}`,
  }
  if (process.env.SQL_SERVER) {
    const password = process.env.SA_PASSWORD ?? 'YourStrong!Passw0rd'
    env.ConnectionStrings__DefaultConnection =
      `Server=${process.env.SQL_SERVER};Database=${database};User ID=sa;Password=${password};Trust Server Certificate=True`
  }
  if (process.env.REDIS) env.ConnectionStrings__Redis = process.env.REDIS

  const args = ['run', '--no-launch-profile', '--project', join(repoRoot, `${name}-service`, 'src')]
  if (process.env.BUILD === '0') args.push('--no-build')

  const out = createWriteStream(join(logDir, `${name}.log`))
  const child = spawn('dotnet', args, { env, stdio: ['ignore', 'pipe', 'pipe'] })
  child.stdout.pipe(out)
  child.stderr.pipe(out)
  child.on('exit', (code) => console.log(`[start] ${name}-service exited (${code}) - see .e2e-logs/${name}.log`))
  children.push(child)
  console.log(`[start] ${name}-service -> http://localhost:${port} (db ${database})`)
}

const stopAll = () => {
  for (const c of children) if (c.exitCode === null) c.kill()
  process.exit(0)
}
process.on('SIGINT', stopAll)
process.on('SIGTERM', stopAll)
