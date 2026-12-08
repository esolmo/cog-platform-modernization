# Plan: one source of truth for customers, agents and users (review finding #20)

Status: **agreed**, December 2026 (decisions recorded below). One PR per phase: phase 0 is PR #9,
phase 1 PR #10, phase 4a PR #11, phase 2 PR #12 (all merged), phase 3 branch `feat/betting-drop-copies`. Phase 4 is split into 4a
(auth-service API and reconciliation) and 4b (admin-service facade and table drop).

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
  index. It was written by hand: `migrations add` also picked up older snapshot drift (since
  fixed: the model now configures every table as the migrations built it, and the snapshot is
  EF-generated again; see betting-service README, Architecture Notes).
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

**Done (phase 3):**

- Removed betting's `InternalController` and provisioning requests, accounts-service's
  `BettingProvisioningService`, its calls on agent create/move and customer create, its HttpClient
  and the `Services:BettingService` setting (appsettings, k8s). The E2E seed no longer calls
  `/api/internal/*`. Deleted `database/repair/2026-12_betting-agent-parents.sql` (its tables are gone).
- Migration `20261205150000_DropAccountsCopies` (hand-written, for the same snapshot-drift reason
  as phase 2) drops `Agents`, `AgentPermissions`, `Customers`, `CustomerBalances`,
  `CustomerLimits` and the old betting `Transactions` table. `AgentPermissions` and
  `Transactions` only hung off the copies. The migration refuses (THROW 50022) if `Transactions`
  has rows, since those were money movements; `Down` recreates the tables empty.
- The betting entities moved to `betting-service/src/Entities` (`BettingService.Entities`); the
  copies and the unused `CasinoProfile` / `CasinoTransaction` were deleted from `shared/domain`,
  which now holds only `Cog.Domain.Common` and no longer references EF Core.
- Soak: there is no deployed dev environment yet (see "Operations log"), so every E2E run is the
  soak. The E2E workflow always uploads the service logs and fails on any `ERR` or `FTL` line in
  them, with a per-service count in the job summary.

## Phase 4: auth-service is the only user store

What the code showed when phase 4 started:

- admin-service's policies already check auth-service's permission names (`Users.Manage`,
  `Roles.Manage`, `System.Config`). admin-service's own `Permissions` table uses another
  vocabulary (`users.view`, ...) and never reaches a token: it is display data only.
- admin-service has roles auth-service lacks (`SuperAdmin`, `TicketWriter`, `AgentManager`,
  `Cashier`, `LinesMaker`, `ReadOnly`, `Supervisor`). Once admin-ui shows auth-service's roles,
  these disappear from it. Before 4b, the owner decides per role: create it in auth-service
  (with auth permissions), map it to an existing role, or drop it. The reconciliation report
  (sections 2, 4 and 6) lists who holds them. **Decided (decision 4): create all seven in
  auth-service.**

1. **Fill the gaps in auth-service's API** (4a, done):
   - `PUT /api/users/{id}`: e-mail, first/last name, max level, active flag, and the full role
     list when `roleIds` is given.
   - `POST /api/users/{id}/reset-password` (admin reset, ends all sessions), `?search=` on the list.
   - `GET/POST/PUT/DELETE /api/roles`. `PUT` carries the permission list, so no separate
     `/permissions` sub-resource is needed. `GET /api/permissions`.
   - Users gain `FirstName`/`LastName`; roles gain `IsSystemRole` (the seeded roles).
   - Safety rules: the last active administrator cannot be demoted or deactivated; system
     roles cannot be deleted or deactivated; roles still held by users cannot be deleted;
     inactive roles grant nothing in tokens.
   - `X-Cog-Acting-User` (shared `ActingUser` helper): with a service token, audit columns
     record "alice via admin-service".

   All require Admin (or `Service` for the facade), with unit and integration tests.
2. **Reconcile the stores first** (4a, done: `database/repair/2026-12_auth-user-reconciliation.sql`,
   dry-run by default, tested on SQL Server 2022):
   - Users only in admin-service: provisioning failed. Create them in auth-service **inactive,
     with an unusable password**; an administrator activates them and resets the password.
     Hashes are not copied.
   - Users in both: auth-service's values win; only empty auth e-mail/name fields are filled.
   - Users only in auth-service: list them for review. They may be agents or customers, which
     are expected to be there.
   - Role and permission differences: produce a report. A person decides; auth-service is the
     default winner, because it is what tokens are built from today.
3. **admin-service becomes a facade** (4b).
   - `UserService` and `RoleService` call auth-service with the service token and pass the acting
     admin's login for auditing.
   - admin-service keeps writing its own `AuditLog`.
   - Drop `AuthProvisioningService`.
   - admin-ui role ids become auth-service role ids; the facade maps `username` ↔ `loginName`
     and `maxAccessLevel` ↔ `maxLevel`.
   **Done (4b, step 3):**

   - auth-service migration `20261206090000_StaffRoles` creates the seven roles, not as system
     roles, with auth permissions translated from admin-service's (table in auth-service's
     README). A role that already exists by name is left alone; rollback refuses (50030) while
     the roles are held. `GET /api/users?userType=Employee` lists staff only.
   - admin-service: `AuthServiceClient` (service token + `X-Cog-Acting-User`) behind
     `UserService` and `RoleService`; auth-service's error codes pass through (404/400/409), plus
     `AUTH_UNAVAILABLE` (503) and `AUTH_REJECTED` (502). `AuthProvisioningService` and the
     `change-password` endpoint are gone (users change passwords at auth-service).
   - Review fixes: the facade refuses to grant roles or permissions beyond the caller's own
     (`403 ESCALATION`; administrators exempt), reaches staff logins only, assigns roles through
     auth-service's new roles-only `PUT /api/users/{id}/roles` (no lost update), and does not
     turn a failed audit write into a 500 after the change was applied.
   - admin-service's `AuditLogs.UserId` is now the auth-service id and `Username` comes from the
     token; migration `20261206100000_AuditLogUsesAuthIds` drops its foreign key to
     `ApplicationUsers`.
   - admin E2E: the user list includes the seeded `admin`; roles show auth permission names; new
     tests list the staff roles and check that a role given in admin-ui reaches the user's token.
   - The users that exist only in admin-service are not moved by this step: run the
     reconciliation script (`database/repair/2026-12_auth-user-reconciliation.sql`) and review it
     before this ships, or they disappear from admin-ui. Run it after auth-service's `StaffRoles` migration:
     it assigns roles by name, so admin users holding the seven staff roles then keep them.

4. **Drop admin-service's tables** (4b): `Users`, `Roles`, `Permissions`, `UserRoles`,
   `RolePermissions`, with backup tables for one release.
   **Done (4b, step 4):**

   - admin-service migration `20261207090000_RetireUserAndRoleTables` (and the equivalent
     hand-written `002_RetireUserAndRoleTables.sql`, since replaced by the EF-generated `005`) moves `ApplicationUsers`,
     `Roles`, `Permissions`, `UserRoles` and `RolePermissions`, with rows, keys and indexes, to the
     `admin_backup` schema. Foreign keys from tables that stay are dropped first (the SQL scripts
     gave `SystemConfigurations` one). Rollback moves them back, and refuses (50031) if any backup
     has been dropped. Both directions skip tables already moved, so the EF migration still
     completes on a database that ran the `002` script first.
   - The hand-written `001_InitialCreate.sql` no longer created the five tables, their indexes or
     the `SystemConfigurations` foreign key. The EF-generated scripts that replaced it create them
     in `001` and retire them in `005`, as the migrations do; each records itself, so none runs twice.
   - The entities, their `DbSet`s and seed data are gone from `AdminDbContext`; the seeds
     `02_admin_permissions.sql` and `03_admin_roles.sql` are deleted (auth-service seeds roles and
     permissions); `05_system_config_defaults.sql` no longer looks up a `system` user.
   - The reconciliation script takes `AdminSchema` (`dbo`, or `admin_backup` after this step), so
     it still runs if this ships in the same release as step 3. Run it before either ships.
   - **Done (the release after step 4):** migration `20261208090000_DropAdminBackupTables` (and
     the hand-written `003_DropAdminBackupTables.sql`, which needed `-v ConfirmDrop=YES` so running
     every script in order never moves and drops in one go; the EF-generated `006` has replaced it)
     drops the five backup tables, any foreign key into
     them, and the schema when nothing else is in it. There is no undo: its rollback changes
     nothing, and rolling back further is refused by `RetireUserAndRoleTables` (50031). Ship it
     only after the reconciliation script has been applied, which can no longer read the old
     users afterwards. Take a database backup first.
   - **Done (release gate, PR #19 follow-up):** the EF drop refuses (50034) while the backups
     still hold users and were moved less than 7 days ago (`sys.tables.modify_date`), unless the
     marker table `admin_backup.ConfirmEarlyDrop` exists. A database that skips a release stops at
     `RetireUserAndRoleTables` and drops the backups at the next deployment. Migrations are
     deployed as a reviewed `dotnet ef migrations script --idempotent` (admin-service README).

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

## Operations log

**2026-12-06, local dev databases (`cog-sql`):**

- auth-service: applied `RefreshTokenRevocationConcurrency`, `UserProfileAndSystemRoles` and
  `StaffRoles`.
- Reconciliation (`AdminDb=COGDB_Admin AdminSchema=dbo AuthDb=COGDB_Auth`): the dry run found
  12 users only in admin-service, all E2E leftovers (`e2euser*`, `edituser*`, `findme*`), no
  conflicting values, no role differences, and 4 admin-only `E2ERole*` roles with no users.
  `Apply=1` created the 12 users in auth-service, inactive. A second dry run creates nothing; it
  lists them under "different values" (`IsActive` 1 in admin, 0 in auth, auth kept), as designed.
- admin-service: then migrated through `DropAdminBackupTables`, with `ConfirmEarlyDrop` (the
  reconciliation had run). The `AuditLogs` foreign key to `ApplicationUsers` is gone; a
  2026-12-04 E2E log's 500 on `PUT /api/config` came from it on the stale schema.
- betting-service: `AccountsServiceIds` refused (50020) on 7 wagers. Checked before clearing
  (decision 3): all 7 were the seed customer `seedcust1`, the same 110/100 straight, placed
  within 9 minutes on 2026-08-30 by E2E runs, with no line shades. Cleared, then migrated through
  `AllowUnpricedTeaserLegs`.
- Lottery play-date audit (`LotteryDb=CogLottery`): corrected 12 tickets; a second dry run found 0.

**No real wagers (decision 3), verified 2026-12-06:** the only betting data anywhere is local
E2E/seed data. There is no deployed environment: `dotnet-services.yml` deploys only on
`refs/heads/main`, and the default branch is `master`, so no deploy job has ever run.

## Decisions (agreed 2026-12-05)

1. **Placement when accounts-service is down: fail with 503.** Placement already needs
   accounts-service for the ledger hold, so a cached directory read adds no new failure mode.
2. **Users that differ between admin and auth: auth-service wins by default.** The phase 4
   reconciliation report is reviewed by the project owner before `Apply`.
3. **No real betting data yet.** Phases 2 and 3 drop and reseed instead of migrating; the
   migration refuses to run against a non-empty `Wagers` table outside Development/Testing.
4. **admin-only roles: create them in auth-service** (all seven, with auth permissions).
5. **Supervisor is read-only** (wagers, lines, accounts, agents, reports view and export).
6. **SuperAdmin is not an administrator.** It holds every permission but is not the `Admin`
   role: it can grant any role except `Admin`, and endpoints that require the `Admin` role still
   need it.

## Also related, not in scope

- `database/migrations/` hand-written DDL duplicates the EF migrations. Generate it from EF in CI
  (`dotnet ef migrations script`) or delete it. It has already drifted: admin-service's `001`
  makes `ApplicationUsers.MaxAccessLevel` an `INT` (EF: `nvarchar(50)`) and gives
  `SystemConfigurations` an `UpdatedByUserId` (EF: `UpdatedBy` text).

- Refresh tokens should move to an `HttpOnly` cookie set by auth-service.

- lottery-service still ignores `PendingModelChangesWarning`, which can hide model/snapshot drift
  like betting-service and admin-service had. Stop ignoring it once a test checks its model.
  (Alerts, casino and accounts stopped ignoring it with their SQL scripts; admin when its model was
  aligned with its migrations.)
