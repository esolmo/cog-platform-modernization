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

**What the staff roles can do today.** The roles added in finding #20, phase 4b (SuperAdmin,
Supervisor, TicketWriter, AgentManager, Cashier, LinesMaker, ReadOnly) have permissions in
auth-service. Of the services, only admin-service and reports-service check permissions.
accounts-, betting- and lottery-service check role names, and they give only Admin and
service tokens access to every account.

So these logins sign in and can browse the game board, and SuperAdmin can use admin-ui.
Otherwise they get 403. A TicketWriter is the exception: betting-service lets it open any
player and post its wagers (legacy BetMaker). The wager records the ticket writer in
`placedBy`; it cannot cancel wagers or change a player's teasers. A Cashier cannot yet post a deposit.

These logins are seeded so the gap is easy to show and to test once it is closed.

| Login | accounts | admin | betting: board | betting: set lines | lottery results | reports |
|-------|:-:|:-:|:-:|:-:|:-:|:-:|
| admin / demoadmin | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ |
| demomaster | ✓ (own tree) | – | ✓ + line shades (own tree) | – | – | – |
| demosub1 | ✓ (own players) | – | ✓ | – | – | – |
| linesmgr1 | – | – | ✓ | ✓ | – | – |
| lotterymgr1 | – | – | ✓ | – | ✓ | – |
| reports1 | – | – | ✓ | – | – | ✓ |
| superadmin1 | – | ✓ | ✓ | – | – | – |
| betmaker1, betmaker2 | – | – | ✓ + wagers for any player | – | – | – |
| supervisor1, linesmaker1, agentmgr1, cashier1, readonly1 | – | – | ✓ | – | – | – |

## Notes

- **reports-ui has no login page yet.** Open http://localhost:5177, then in the browser
  console run the line below and reload:

  ```js
  fetch('/api/auth/login', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ loginName: 'admin', password: 'Admin123!' }) }).then((r) => r.json()).then((d) => localStorage.setItem('accessToken', d.accessToken))
  ```

- The casino lobby calls the external casino provider configured in
  `casino-service/src/appsettings.json`; without access to it, games do not launch.
- Alerts e-mail is not configured: alerts that would send mail log the failure.
- SQL Server runs as `linux/amd64` (on Apple silicon through emulation).
