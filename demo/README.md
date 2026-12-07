# Running the whole platform locally (demo)

`docker-compose.yml` at the repository root starts SQL Server, Redis, the eight .NET
services, the six UIs and a one-shot seed job on one machine.

> **Not for production.** The services run in the Development environment: they apply
> their EF migrations at startup, accept the committed development JWT key and use a
> well-known `sa` password. Production runs on EKS and S3 (see `terraform/`).

## Start

```bash
docker compose up -d --build     # first build takes several minutes
docker compose logs -f seed      # wait for "[seed] done"
```

If SQL Server or Redis already run on this machine, move the demo's host ports:

```bash
SQL_HOST_PORT=14330 REDIS_HOST_PORT=16379 docker compose up -d --build
```

Every port binds to `127.0.0.1`, because the `sa` password and the JWT key are public. To show the
demo from another machine on a trusted network, start with `DEMO_BIND_ADDRESS=0.0.0.0`.

Stop with `docker compose down`; add `-v` to drop the databases and start from nothing.
Run the seed again (it is idempotent) with `docker compose run --rm seed`.

## Open

| App | URL | Service (Swagger at `/swagger`) |
|-----|-----|-----------------------------|
| Betting (bet makers) | http://localhost:5173 | betting-service http://localhost:5050 |
| Accounts (agents, customers) | http://localhost:5174 | accounts-service http://localhost:5020 |
| Admin | http://localhost:5175 | admin-service http://localhost:5030 |
| Lottery | http://localhost:5176 | lottery-service http://localhost:5060 |
| Reports | http://localhost:5177 | reports-service http://localhost:5070 |
| Casino | http://localhost:5178 | casino-service http://localhost:5080 |
| | | auth-service http://localhost:5010, alerts-service http://localhost:5040 |

Each UI is its production build served by nginx, which forwards `/api` (and `/hubs`
for the betting UI's live alerts) to the services exactly as the Vite dev server does
(`demo/nginx/<ui>.conf`).

## Demo data

The seed job runs `scripts/e2e/seed.mjs` (the fixtures the E2E suites use), then
`scripts/demo/seed-demo.mjs`. Both are idempotent.

- **Agent hierarchy:** `demomaster` (MasterAgent) has two sub-agents, `demosub1` and `demosub2`.
- **Players:** `player01`–`player05` under `demosub1` and `player06`–`player10` under
  `demosub2`, with credit limits from 500 to 5,000. They log in to the betting, lottery and
  casino UIs.
- **Games:** 17 games over the next week in NFL, NCAAF, NBA, NCAAB, MLB, NHL, soccer,
  boxing/MMA and tennis. Each has the lines its sport uses: spread (run line or puck line),
  total and moneyline. The e2e seed adds Cowboys @ Eagles.
- **Lottery:** Pick 3 / Pick 4 drawings for the next 7 days, plus one drawing that has
  already been held, waiting for its result.

### Logins

All use the password `P@ssw0rd!`, except `admin` (`Admin123!`).

| Login | Role | Use it in |
|-------|------|-----------|
| `admin`, `demoadmin` | Admin | every UI |
| `demomaster`, `agent1` | MasterAgent | accounts-ui (all agents and players below it); betting-ui Line Shades (own tree) |
| `demosub1`, `demosub2` | SubAgent | accounts-ui (its own players) |
| `player01`…`player10`, `seedcust1` | Customer (CustomerWeb) | betting-ui, lottery-ui, casino-ui |
| `linesmgr1` | LinesManager | betting-ui (create games, set lines) |
| `lotterymgr1` | LotteryManager | lottery-ui (Results, Prizes) |
| `reports1` | ReportsViewer | reports-ui |
| `superadmin1` | SuperAdmin | admin-ui (users, roles, configuration) |
| `betmaker1`, `betmaker2` | TicketWriter (bet maker) | betting-ui: open any player by login or ID and post its wagers |
| `linesmaker1` | LinesMaker | see below |
| `supervisor1` | Supervisor | see below |
| `agentmgr1` | AgentManager | see below |
| `cashier1` | Cashier | see below |
| `readonly1` | ReadOnly | see below |

**What the staff roles can do.** The staff roles (SuperAdmin, Supervisor, TicketWriter,
AgentManager, Cashier, LinesMaker, ReadOnly) are Employee logins. Services authorize them by
the permissions auth-service gives their role (admin-ui → Roles), not by role name, so an
administrator who edits a role's permissions changes what it can do. Staff act on the whole
book, not on one agent hierarchy. Agent and customer tokens carry permissions too, but those
never widen the agent's hierarchy or the customer's own account.

- **accounts-ui:** a Cashier finds any player and posts deposits and withdrawals (cash, wire,
  check, bank transfer), alone or in a batch; adjustments (free play, credit adjustments,
  corrections) need Accounts.Write. An AgentManager manages players, their transactions and
  the agent hierarchy. Supervisor, ReadOnly and TicketWriter view players (Supervisor and
  ReadOnly also agents) and change nothing. SuperAdmin does everything.
- **betting-ui:** a TicketWriter opens any player and posts its wagers (legacy BetMaker). The
  wager records the ticket writer in `placedBy`; it cannot cancel wagers or change a player's
  teasers. A LinesMaker sets spreads, moneylines and totals and any agent's shades, but neither
  sets up nor grades games (LinesManager). Supervisor, ReadOnly, AgentManager, LinesMaker and
  TicketWriter review any agent's pending wagers (Pending Wagers asks for the agent). SuperAdmin
  also cancels any wager and grades games.
- **reports-ui:** staff holding Reports.View (ReportsViewer, Supervisor, SuperAdmin, ReadOnly
  and LinesManager) read every report; TicketWriter, Cashier, AgentManager and LinesMaker hold
  no report permission.
- **lottery-ui:** staff holding Lottery.Manage (SuperAdmin) post results, grade drawings and set
  prizes like a LotteryManager. Correcting a posted result stays with Admin.

| Login | accounts | admin | betting: board | betting: set lines | lottery results | reports |
|-------|:-:|:-:|:-:|:-:|:-:|:-:|
| admin / demoadmin | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ |
| demomaster | ✓ (own tree) | – | ✓ + line shades (own tree) | – | – | ✓ (own hierarchy) |
| demosub1 | ✓ (own players) | – | ✓ | – | – | – |
| linesmgr1 | – | – | ✓ | ✓ | – | ✓ |
| lotterymgr1 | – | – | ✓ | – | ✓ | – |
| reports1 | – | – | ✓ | – | – | ✓ |
| superadmin1 | ✓ | ✓ | ✓ + any wager, grading | ✓ | ✓ | ✓ |
| betmaker1, betmaker2 | view | – | ✓ + wagers for any player, review wagers | – | – | – |
| supervisor1 | view | – | ✓ + review wagers | – | – | ✓ |
| agentmgr1 | ✓ | – | ✓ + review wagers | – | – | – |
| cashier1 | deposits, withdrawals | – | ✓ | – | – | – |
| readonly1 | view | – | ✓ + review wagers | – | – | ✓ |
| linesmaker1 | – | – | ✓ + line shades (any agent), review wagers | ✓ | – | – |

### Checking the staff roles

`node scripts/demo/verify-staff.mjs` signs in as every staff login and calls accounts, betting,
reports and lottery: each role must reach what its permissions allow and get 403 for the rest.
It writes nothing (allowed calls target ids that do not exist, or send an invalid body). CI runs
it after the demo seed. Against the demo, point it at the host ports:

```bash
node scripts/demo/verify-staff.mjs
# when another program answers on localhost:5070 (see Troubleshooting), go through the UI's nginx:
REPORTS_URL=http://127.0.0.1:5177 node scripts/demo/verify-staff.mjs
```

## Notes

- **Reports** (http://localhost:5177): Admin and staff holding Reports.View (ReportsViewer,
  Supervisor, SuperAdmin, ReadOnly, LinesManager) read every report. Master agents and agents read their own hierarchy and their own login's wager
  activity; the report forms start from their agent id. Sub-agents hold no report permission,
  and logins without one are turned away at the sign-in page.

- The casino lobby calls the external casino provider configured in
  `casino-service/src/appsettings.json`; without access to it, games do not launch.
- Alerts e-mail is not configured: alerts that would send mail log the failure.
- SQL Server runs as `linux/amd64` (on Apple silicon through emulation).

## Troubleshooting

- **A service's host port answers as another service.** With Rancher Desktop, recreating
  containers (`docker compose up -d --build`) can leave its port forwarder pointing a host port
  at the wrong container: once `localhost:5070` served lottery-service. Check with
  `curl -s http://127.0.0.1:5070/swagger/v1/swagger.json | head -5`. Restarting Rancher Desktop
  fixes it; meanwhile each UI's nginx (`http://localhost:5173`-`5178`, `/api/...`) still reaches
  the right service inside Docker.
- **Calling lottery-service from Node or a browser fails on port 5060.** 5060 (SIP) is on the
  WHATWG fetch "bad ports" list, so `fetch()` refuses it. Use lottery-ui's nginx
  (`http://localhost:5176/api/lottery/...`) or `node:http`, as `scripts/lib/seed-client.mjs` does.
