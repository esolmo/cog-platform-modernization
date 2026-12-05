# Plan: one source of truth for customers, agents and users (review finding #20)

Status: **agreed**, December 2026 (decisions recorded below). Phase 0 is PR #9, phase 1 PR #10, phase 4a PR #11, phase 2 branch `feat/betting-accounts-ids` (based on #10). Branch for the work: one PR per phase, below.

## Problem

Two pairs of services each keep their own copy of the same data, and the copies are only
synchronized when a record is **created**:

| Data | Owner (should be) | Copy | How the copy is filled |
| --- | --- | --- | --- |
| Customers, agents, agent tree, wager limits | accounts-service | betting-service `Customer`, `Agent`, `CustomerLimits`, `CustomerBalance` | accounts calls `POST /api/internal/{agents,customers}` on create |
| Users, roles, permissions | auth-service (it issues the tokens) | admin-service `Users`, `Roles`, `Permissions`, `UserRoles`, `RolePermissions` | admin calls auth `POST /api/users` on create |

### What is broken today because of it

1. **Wrong agent tree in betting-service (authorization bug).** accounts sends the parent's
   *accounts* id; betting looks it up as a *betting* id
   (`betting-service/src/Controllers/InternalController.cs:34`). A sub-agent gets no parent, or the
   wrong one. `BettingAccessService` walks `ParentAgentId` to decide which wagers an agent may see,
   so a master agent can miss its sub-agents' wagers, and an unrelated agent can see them.
2. **Updates never propagate.**
   - accounts → betting: wager-limit changes, agent moves (`POST /api/agents/{id}/move`), renames.
     Suspension is covered only because the ledger hold refuses inactive customers.
   - admin → auth: editing a user, assigning roles, resetting a password, deleting a user. The
     admin UI shows the change, but logins and tokens still use auth-service's old data.
3. **Silent failures.** Provisioning errors are logged and swallowed, so a record can exist in one
   service and not the other with nothing to show for it.
4. **Two id spaces.** Betting's `Wager.CustomerId` / `AgentId` are betting ids. Every other service
   uses accounts ids (the token's `domain_id`), so betting has to match callers by login name.

## Target

- **accounts-service owns** customers, agents, the agent tree, customer status, and wager limits.
  betting-service stores only accounts ids and reads the rest from accounts-service.

- **auth-service owns** users, roles and permissions. admin-service keeps system configuration
  and its audit log. For user and role management it becomes a thin facade over auth-service, so
  admin-ui does not change.

- No `/api/internal/*` provisioning between them.

### Why read-through calls, not event replication

Betting reads one customer and one agent tree per wager placement, and the data changes rarely.
A synchronous call with a short cache is enough, and it needs no new infrastructure. Event
replication (outbox plus Redis Streams or SNS/SQS) would keep a copy in sync, but it is a bigger
build and still leaves a copy to drift. Revisit only if placement latency or accounts-service
availability becomes a problem: the cache is the first lever, and replication can come later
behind the same client interface.

## Phase 0: stop the bleeding (small, do first)

1. Provision an agent's parent by **login name**, not id: accounts sends `parentLoginName`, and
   betting resolves it with `Agents.FirstOrDefault(a => a.LoginName == parentLoginName)`.
2. One-off repair script `database/scripts/betting-fix-agent-parents.sql`. It rebuilds
   `Agent.ParentAgentId` in the betting DB from accounts' tree, joining the two databases by
   login name. Dry-run mode prints the changes first.
3. Make provisioning failures visible: add a metric/log event `provisioning_failed` with the
   entity and login, so drift shows up on a dashboard instead of only in a log line.

**Checkpoint:** a new integration test creates master → agent → sub-agent through accounts, and
asserts that betting's tree matches and the master agent sees a sub-agent's wager. Betting E2E
suite passes.

## Phase 1: directory API in accounts-service

Add a read-only endpoint for services (role `Service`), returning only what other services need:

```text
GET /api/directory/customers/{id}
GET /api/directory/customers/by-login/{loginName}
  -> { id, loginName, agentId, status, wagerLimits { maxStraight, maxParlay, maxTeaser, maxIfBet, minWager } }
GET /api/directory/agents/{id}/subtree
  -> { agentId, agentIds: [...] }   (the agent and everything under it)
```

In `shared/service-defaults`, add `IAccountsDirectoryClient` next to the ledger client:

- service token
- `HybridCache` with a 30 s TTL for customers and 60 s for subtrees
- returns `null` on failure, never a guessed value

Tests:

- unit tests for the client (status-code mapping and caching)
- integration tests for the endpoints, including a negative test that a user token gets 403

**Checkpoint:** client and endpoints merged; nothing uses them yet.

## Phase 2: betting-service uses accounts ids

There is no real betting data yet (decision 3), so this phase changes the schema in place
instead of migrating data:

1. **Schema:** `Wager.CustomerId` / `AgentId` now hold accounts-service ids. A new EF
   migration drops the foreign keys to betting's `Customers` / `Agents` tables. Dev and E2E
   databases are dropped and reseeded (`scripts/e2e/seed.mjs`); no backfill.
2. **Guard:** before the migration runs, it checks that `Wagers` is empty or the environment is
   Development/Testing, and stops otherwise. If real data appears before this phase ships, the
   backfill step (map ids by login name) comes back.
3. **Switch reads:**
   - `BettingAccessService` uses `CogPrincipal.CustomerId` / `AgentId` (the token's `domain_id`)
     and the directory subtree, instead of matching login names and walking betting's tree.
   - `WagerService.CreateWagerAsync` loads the customer and the wager limits from the directory.
     If accounts-service is unavailable, placement fails with 503 (the same rule as the ledger
     hold).
   - The `customerId` query parameter and the `WagerResponse` ids are accounts ids. betting-ui
     already gets `domain_id` at login, so it needs no change. Confirm this with the E2E suite.

**Checkpoint:**

- betting unit and integration tests pass with a directory fake.
- E2E (14 betting tests) passes.
- A canary period in dev compares old and new scope decisions in a log line, and they agree.

**Done (phase 2):**

- Migration `20261205120000_AccountsServiceIds` drops `FK_Wagers_Customers_CustomerId` and
  `FK_LineShades_Agents_AgentId`, adds `Wagers.CustomerLoginName` and an `(AgentId, Status)`
  index. It was written by hand: `migrations add` also picked up older snapshot drift, which is
  a separate follow-up (see betting-service README, Known Issues).
- The guard is in the migration (THROW 50020 while rows exist; 50021 on rollback), which protects
  every environment. `AccountsIdsMigrationGuard` deletes test rows on Development startup.
- Access to a customer's wagers follows the customer's current agent (as before phase 2);
  `Wager.AgentId` records the agent at placement and drives the agent lists.
- Shades: `LinesController` validates the agent against the directory (unknown → 422,
  accounts-service down → 503).
- Limits follow the directory contract: no limits row means no restriction, and 0 means no limit.
  Parlay legs are now enforced, and the parlay to-win is capped at the maximum payout (legacy rule).
- `scripts/e2e/seed.mjs` exports `E2E_CUSTOMER_ID` (the accounts id) for the betting-ui suite.
- Not done: the canary comparison. With no real data, the old and new scope decisions could only
  be compared on seed data, which the integration tests already cover.

## Phase 3: remove betting's copies

1. Remove `InternalController`, `BettingProvisioningService` and its accounts-side callers.
2. Migration: drop the `Customers`, `Agents`, `CustomerLimits` and `CustomerBalances` tables
   from the betting DB (`Wager.CustomerId` / `AgentId` stay; they hold accounts ids since
   phase 2). No backup tables are needed while there is no real data (decision 3).
3. Remove those entities from betting's `DbContext` and from `shared/domain`. Only
   betting-service uses `Cog.Domain.Entities`; auth and casino use only `Cog.Domain.Common`.
   The remaining entities (`Game`, `Wager`, ...) belong to betting alone, so consider moving them
   into betting-service and keeping `shared/domain` for the common types.

**Checkpoint:** the full test run (all services plus E2E) is green, and a 1-release soak in dev
shows no errors.

## Phase 4: auth-service is the only user store

1. **Fill the gaps in auth-service's API.** It has create, delete, password, and role
   assign/remove. It needs:
   - `PUT /api/users/{id}` (email, max access level, active flag)
   - `GET/POST/PUT/DELETE /api/roles`
   - `GET /api/permissions`
   - `PUT /api/roles/{id}/permissions`

   All require Admin (or `Service` for the facade), with tests.
2. **Reconcile the stores first** (script, dry-run by default):
   - Users only in admin-service: provisioning failed. Create them in auth-service with a forced
     password reset. Hashes are not copied: auth-service has no import endpoint, and adding one
     is not worth the risk.
   - Users only in auth-service: list them for review. They may be agents or customers, which
     are expected to be there.
   - Role and permission differences: produce a report. A person decides; auth-service is the
     default winner, because it is what tokens are built from today.
3. **admin-service becomes a facade.**
   - `UserService` and `RoleService` call auth-service with the service token and pass the acting
     admin's login for auditing.
   - admin-service keeps writing its own `AuditLog`.
   - Drop `AuthProvisioningService`.
4. **Drop admin-service's tables:** `Users`, `Roles`, `Permissions`, `UserRoles`,
   `RolePermissions`, with backup tables for one release.

**Checkpoint:**

- admin E2E (20 tests) passes.
- A new E2E test changes a user's role in admin-ui, logs in as that user, and checks the new
  permission is in the token.

## Order, size and risk

| Phase | Size | Risk | Depends on |
| --- | --- | --- | --- |
| 0: fix parent provisioning, repair, alerting | S (1–2 days) | Low | none |
| 1: directory API and client | M (2–3 days) | Low | none |
| 2: betting on accounts ids | M (3–4 days, no backfill) | Medium: wager placement path | 1 |
| 3: remove betting copies | S (1–2 days) | Low after phase 2 soak | 2 |
| 4: auth-service as user store | L (4–6 days) | **Medium**: user/role reconciliation | none (can run in parallel with 1–3) |

Phase 0 should ship on its own and soon, because it fixes an authorization bug.

## Decisions (agreed 2026-12-05)

1. **Placement when accounts-service is down: fail with 503.** Placement already needs
   accounts-service for the ledger hold, so a cached directory read adds no new failure mode.
2. **Users that differ between admin and auth: auth-service wins by default.** The phase 4
   reconciliation report is reviewed by the project owner before `Apply`.
3. **No real betting data yet.** Phases 2 and 3 drop and reseed instead of migrating; the
   migration refuses to run against a non-empty `Wagers` table outside Development/Testing.

## Also related, not in scope

- `database/migrations/` hand-written DDL duplicates the EF migrations. Generate it from EF in CI
  (`dotnet ef migrations script`) or delete it.

- Refresh tokens should move to an `HttpOnly` cookie set by auth-service.
