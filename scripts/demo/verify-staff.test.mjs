// Unit tests for the staff-role checks (node --test scripts/). The checks against a real stack
// run in the E2E workflow ("Demo staff roles").
import { test } from 'node:test'
import assert from 'node:assert/strict'
import { CHECKS, meets } from './verify-staff.mjs'
import { STAFF } from './seed-demo.mjs'

test('every seeded staff role has checks', () => {
  for (const { role } of STAFF) assert.ok(CHECKS[role]?.length, `no checks for ${role}`)
})

test('every role is checked for at least one thing it may not do, except Admin', () => {
  for (const [role, checks] of Object.entries(CHECKS)) {
    if (role === 'Admin') continue
    assert.ok(checks.some(([, , , , expected]) => expected === 'deny'), `${role} has no refusal check`)
  }
})

test('no check writes: every allowed write targets a missing id or sends an invalid body', () => {
  const ctx = { agentId: 1 }
  for (const checks of Object.values(CHECKS)) {
    for (const [label, method, path, body] of checks) {
      if (method === 'GET') continue
      const url = path(ctx)
      const harmless = url.includes('999999') || body?.customerId === 999_999 || (body && Object.keys(body).length === 0)
      assert.ok(harmless, `${label} could change the demo data`)
    }
  }
})

test('meets: allow is anything but 401/403, deny is exactly 403', () => {
  assert.equal(meets(404, 'allow'), true)
  assert.equal(meets(400, 'allow'), true)
  assert.equal(meets(403, 'allow'), false)
  assert.equal(meets(401, 'allow'), false)
  assert.equal(meets(403, 'deny'), true)
  assert.equal(meets(404, 'deny'), false)
  assert.equal(meets(200, 200), true)
  assert.equal(meets(404, 200), false)
})
