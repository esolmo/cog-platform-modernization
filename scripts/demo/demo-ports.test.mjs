// The demo's host ports (docker-compose.yml) and the URLs the host-side scripts use for them
// (demo/urls.env) must agree, and stay clear of the dev ports and ports known to fail on Windows.
import { test } from 'node:test'
import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { resolve } from 'node:path'
import { repoRoot } from '../lib/seed-client.mjs'

const compose = readFileSync(resolve(repoRoot, 'docker-compose.yml'), 'utf8')
const urlsEnv = readFileSync(resolve(repoRoot, 'demo/urls.env'), 'utf8')

/** NAME_HOST_PORT -> default host port, from `${NAME_HOST_PORT:-15010}:` in the compose file. */
const hostPorts = Object.fromEntries(
  [...compose.matchAll(/\$\{([A-Z_]+_HOST_PORT):-(\d+)\}:\d+/g)].map(([, name, port]) => [name, Number(port)]))

/** AUTH_URL -> 15010, from demo/urls.env. */
const urlPorts = Object.fromEntries(
  [...urlsEnv.matchAll(/^([A-Z_]+_URL)=http:\/\/127\.0\.0\.1:(\d+)\s*$/gm)].map(([, name, port]) => [name, Number(port)]))

test('every published port has a configurable default', () => {
  const published = [...compose.matchAll(/^\s*ports: \["(.*)"\]/gm)].map(([, spec]) => spec)
  assert.ok(published.length >= 16, `only ${published.length} published ports found`)
  for (const spec of published) assert.match(spec, /^\$\{DEMO_BIND_ADDRESS:-127\.0\.0\.1\}:\$\{[A-Z_]+_HOST_PORT:-\d+\}:\d+$/, spec)
})

test('demo/urls.env names the compose host port of each service the scripts call', () => {
  const services = ['AUTH', 'ACCOUNTS', 'BETTING', 'LOTTERY', 'REPORTS']
  for (const name of services) {
    assert.equal(urlPorts[`${name}_URL`], hostPorts[`${name}_HOST_PORT`], `${name}_URL vs ${name}_HOST_PORT`)
  }
  assert.deepEqual(Object.keys(urlPorts).sort(), services.map((name) => `${name}_URL`).sort())
})

test('the demo ports are unique and avoid the dev ports and known-bad ones', () => {
  const ports = Object.values(hostPorts)
  assert.equal(new Set(ports).size, ports.length, 'two demo services share a host port')
  // 50x0/517x: services and UIs run natively; 5040: Windows CDPSvc; 5060: WHATWG fetch bad port.
  for (const port of ports) {
    assert.ok(!(port >= 5000 && port < 5200), `${port} is a dev port`)
    assert.ok(port !== 1433 && port !== 6379, `${port} collides with a local SQL Server or Redis`)
  }
})
