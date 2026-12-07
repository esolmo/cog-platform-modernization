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

## Logins

| Login | Password | Role |
|-------|----------|------|
| `admin` | `Admin123!` | Admin |
| `agent1` | `P@ssw0rd!` | MasterAgent |
| `seedcust1` | `P@ssw0rd!` | Customer (CustomerWeb) |
| `lotterymgr1` | `P@ssw0rd!` | LotteryManager |

The seed also adds the NFL game Cowboys @ Eagles with a spread, Pick 3 / Pick 4 drawings
for the next 7 days and the tables reports-service reads.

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
