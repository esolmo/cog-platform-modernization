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

The demo's host ports sit in their own block, apart from the ports the services and UIs use
when run with `dotnet run` / `npm run dev` (50x0, 517x), so both can run at once:

| | Host ports | Move one with |
|---|---|---|
| UIs | 15173–15178 | `BETTING_UI_HOST_PORT`, `ACCOUNTS_UI_HOST_PORT`, ... |
| Services | 15010–15080 | `AUTH_HOST_PORT`, `ACCOUNTS_HOST_PORT`, ... |
| SQL Server, Redis | 14330, 16379 | `SQL_HOST_PORT`, `REDIS_HOST_PORT` |

For example `REPORTS_HOST_PORT=25070 docker compose up -d` if something else holds 15070.

Every port binds to `127.0.0.1`, because the `sa` password and the JWT key are public. To show the
demo from another machine on a trusted network, start with `DEMO_BIND_ADDRESS=0.0.0.0`.

Stop with `docker compose down`; add `-v` to drop the databases and start from nothing.
Run the seed again (it is idempotent) with `docker compose run --rm seed`.

## Open

| App | URL | Service (Swagger at `/swagger`) |
|-----|-----|-----------------------------|
| Betting (bet makers) | http://localhost:15173 | betting-service http://localhost:15050 |
| Accounts (agents, customers) | http://localhost:15174 | accounts-service http://localhost:15020 |
| Admin | http://localhost:15175 | admin-service http://localhost:15030 |
| Lottery | http://localhost:15176 | lottery-service http://localhost:15060 |
| Reports | http://localhost:15177 | reports-service http://localhost:15070 |
| Casino | http://localhost:15178 | casino-service http://localhost:15080 |
| | | auth-service http://localhost:15010, alerts-service http://localhost:15040 |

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
it after the demo seed. `demo/urls.env` points it at the demo's host ports (its defaults are the
`dotnet run` ports, which CI uses):

```bash
node --env-file=demo/urls.env scripts/demo/verify-staff.mjs
```

The seed scripts take the same file, e.g. `node --env-file=demo/urls.env scripts/demo/seed-demo.mjs`.
If you moved a service's host port, change its URL in `demo/urls.env` too.

### Importing the legacy site's accounts and games

With the containerized legacy site running (`Cog-web-betting`, `docker compose up -d`), this copies
its agents, sub-agents, players, open games and teasers into the demo, and gives every imported
login the password `P@ssw0rd!`:

```bash
node --env-file=demo/urls.env scripts/legacy-import/import-legacy.mjs
```

The same logins then work on both sites: `DEMO`, `DEMO101`…`DEMO203` (players), `DEMOAGENT`
(master agent), `DEMOAG1` and `DEMOAG2` (agents). See
[scripts/legacy-import/README.md](../scripts/legacy-import/README.md).

## Notes

- **Reports** (http://localhost:15177): Admin and staff holding Reports.View (ReportsViewer,
  Supervisor, SuperAdmin, ReadOnly, LinesManager) read every report. Master agents and agents read their own hierarchy and their own login's wager
  activity; the report forms start from their agent id. Sub-agents hold no report permission,
  and logins without one are turned away at the sign-in page.

- The casino lobby calls the external casino provider configured in
  `casino-service/src/appsettings.json`; without access to it, games do not launch.
- Alerts e-mail is not configured: alerts that would send mail log the failure.
- SQL Server runs as `linux/amd64` (on Apple silicon through emulation).

## Troubleshooting

- **A port is taken, or answers as the wrong service.** Before 2026-12 the demo used the dev
  ports (50x0, 517x), and two of them failed on Windows:
  - Windows' Connected Devices Platform service (CDPSvc) listens on `0.0.0.0:5040`;
  - Rancher Desktop's port forwarder (`host-switch.exe`) kept `127.0.0.1:5070` pointed at
    lottery-service after the containers were recreated.

  Hence the 1xxxx block. To see who holds a port, run `netstat -ano | findstr :15070`, then
  `tasklist /svc /fi "PID eq <pid>"`. If it isn't the demo, move the demo's port (`*_HOST_PORT`,
  above). If Rancher's `host-switch` forwards a port to the wrong container, restart Rancher
  Desktop. To check which service answers, call a route only it has, e.g.
  `curl -s -o /dev/null -w '%{http_code}' http://127.0.0.1:15070/api/reports/wagers` gives 401
  from reports-service and 404 from anything else. Each UI's nginx (`/api/...`) always reaches
  the right service inside Docker.
- **Calling lottery-service's dev port 5060 from Node or a browser fails.** 5060 (SIP) is on the
  WHATWG fetch "bad ports" list, so `fetch()` refuses it. The demo's 15060 is not affected;
  `scripts/lib/seed-client.mjs` uses `node:http`, which works on either.
