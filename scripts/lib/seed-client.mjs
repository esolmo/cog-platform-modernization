// =============================================================================
// Helpers shared by the seed scripts (scripts/e2e/seed.mjs, scripts/demo/seed-demo.mjs):
// HTTP calls to the services, logins, auth-service user lookups and sqlcmd.
// DEV / CI / DEMO ONLY.
// =============================================================================

import { spawnSync } from 'node:child_process'
import { readFileSync } from 'node:fs'
import http from 'node:http'
import { dirname, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'

export const repoRoot = resolve(dirname(fileURLToPath(import.meta.url)), '..', '..')

/** Service base URLs (overridable for docker-compose, where services listen on <name>:8080). */
export const urls = {
  auth: process.env.AUTH_URL ?? 'http://localhost:5010',
  accounts: process.env.ACCOUNTS_URL ?? 'http://localhost:5020',
  betting: process.env.BETTING_URL ?? 'http://localhost:5050',
  lottery: process.env.LOTTERY_URL ?? 'http://localhost:5060',
}

export const ADMIN = { loginName: 'admin', password: 'Admin123!' }

export const makeLog = (prefix) => (msg) => console.log(`[${prefix}] ${msg}`)
const log = makeLog('seed')

// ─── HTTP ────────────────────────────────────────────────────────────────────

// Uses node:http rather than fetch(): lottery-service's dev port 5060 is on the
// WHATWG fetch "bad ports" list (SIP), so fetch() refuses to connect to it.
export function httpRequest(method, url, { headers = {}, body } = {}) {
  return new Promise((resolvePromise, reject) => {
    const req = http.request(url, { method, headers }, (res) => {
      let text = ''
      res.setEncoding('utf8')
      res.on('data', (chunk) => (text += chunk))
      res.on('end', () => resolvePromise({ status: res.statusCode, text }))
    })
    req.on('error', reject)
    if (body !== undefined) req.write(body)
    req.end()
  })
}

/** Calls a JSON API; throws on a status outside 2xx unless listed in <allow>. */
export async function api(method, url, { token, body, allow = [] } = {}) {
  const { status, text } = await httpRequest(method, url, {
    headers: {
      'Content-Type': 'application/json',
      ...(token ? { Authorization: `Bearer ${token}` } : {}),
    },
    body: body === undefined ? undefined : JSON.stringify(body),
  })
  const data = text ? safeJson(text) : null
  const ok = status >= 200 && status < 300
  if (!ok && !allow.includes(status)) {
    throw new Error(`${method} ${url} -> ${status}: ${text.slice(0, 500)}`)
  }
  return { status, data }
}

function safeJson(text) {
  try {
    return JSON.parse(text)
  } catch {
    return text
  }
}

export const itemsOf = (data) => (Array.isArray(data) ? data : (data?.items ?? []))

export async function waitForService(name, baseUrl, timeoutMs = 300_000) {
  const deadline = Date.now() + timeoutMs
  // /health is not guaranteed on every service; any HTTP answer means Kestrel is up.
  for (;;) {
    try {
      await httpRequest('GET', `${baseUrl}/health`)
      log(`${name} is up (${baseUrl})`)
      return
    } catch {
      if (Date.now() > deadline) throw new Error(`${name} did not come up at ${baseUrl}`)
      await new Promise((r) => setTimeout(r, 2000))
    }
  }
}

export async function waitForServices(names = Object.keys(urls)) {
  for (const name of names) await waitForService(`${name}-service`, urls[name])
}

// ─── Logins and auth-service users ───────────────────────────────────────────

/** An access token, or null when the login is refused. */
export async function login(loginName, password) {
  const { status, data } = await api('POST', `${urls.auth}/api/auth/login`, {
    body: { loginName, password },
    allow: [400, 401],
  })
  return status === 200 ? data.accessToken : null
}

/** Retries the admin login until the EF migration that seeds the admin user has run. */
export async function loginAdmin(timeoutMs = 60_000) {
  const deadline = Date.now() + timeoutMs
  for (;;) {
    const token = await login(ADMIN.loginName, ADMIN.password).catch(() => null)
    if (token) return token
    if (Date.now() > deadline) throw new Error('admin login failed - has auth-service applied its migrations?')
    await new Promise((r) => setTimeout(r, 2000))
  }
}

export async function findAuthUser(adminToken, loginName) {
  for (let page = 1; ; page++) {
    const { data } = await api('GET', `${urls.auth}/api/users?page=${page}&pageSize=100`, { token: adminToken })
    const items = itemsOf(data)
    const match = items.find((u) => u.loginName?.toLowerCase() === loginName.toLowerCase())
    if (match) return match
    if (items.length < 100) return null
  }
}

/** Sets a user's password as an administrator (every session of the user ends). */
export async function resetPassword(adminToken, userId, newPassword) {
  await api('POST', `${urls.auth}/api/users/${userId}/reset-password`, {
    token: adminToken,
    body: { newPassword },
  })
}

/**
 * Makes sure the auth-service login exists, holds <role> and logs in with <password>: a
 * missing login is created; an existing one (e.g. one accounts-service provisioned with a
 * temporary password) gets <password> set by the administrator reset.
 */
export async function ensureLogin(adminToken, { loginName, userType, domainEntityId, role }, { password, createdBy, emailDomain, log: logLine = log }) {
  let user = await findAuthUser(adminToken, loginName)
  if (!user) {
    const { data } = await api('POST', `${urls.auth}/api/users`, {
      token: adminToken,
      body: {
        loginName,
        password,
        email: `${loginName.toLowerCase()}@${emailDomain}`,
        userType,
        domainEntityId,
        roleNames: [role],
        createdBy,
      },
    })
    user = data
    logLine(`created ${role} login ${loginName}`)
  }
  if (!(await login(loginName, password))) {
    await resetPassword(adminToken, user.id, password)
    logLine(`reset the password of ${loginName}`)
    if (!(await login(loginName, password))) throw new Error(`${loginName} cannot log in with the reset password`)
  }
  return user
}

// ─── SQL ─────────────────────────────────────────────────────────────────────

function sqlcmdArgv() {
  if (process.env.SQLCMD) return process.env.SQLCMD.split(' ').filter(Boolean)
  const container = process.env.SQL_CONTAINER ?? 'cog-sql'
  const saPassword = process.env.SA_PASSWORD ?? 'YourStrong!Passw0rd'
  return ['docker', 'exec', '-i', container, '/opt/mssql-tools18/bin/sqlcmd',
    '-S', 'localhost', '-U', 'sa', '-P', saPassword, '-C', '-b']
}

/** Runs a T-SQL file of the repository through sqlcmd (SQLCMD, or docker exec into SQL_CONTAINER). */
export function runSqlFile(relativePath, database) {
  const sql = readFileSync(resolve(repoRoot, relativePath), 'utf8')
  const [cmd, ...args] = sqlcmdArgv()
  if (database) args.push('-d', database)
  // MSYS_NO_PATHCONV stops Git Bash on Windows from mangling /opt/... paths.
  const result = spawnSync(cmd, args, {
    input: sql,
    encoding: 'utf8',
    env: { ...process.env, MSYS_NO_PATHCONV: '1' },
  })
  if (result.status !== 0) {
    throw new Error(`sqlcmd failed for ${relativePath}:\n${result.stdout}\n${result.stderr ?? result.error}`)
  }
  log(`applied ${relativePath}${database ? ` (${database})` : ''}`)
}
