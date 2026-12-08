# COG Platform Modernization

Modernized architecture for the COG betting and casino management platform. Replaces a 2014-era stack (Delphi Win32 services, WCF, Classic ASP, Node.js) with cloud-native .NET 10 microservices, React TypeScript SPAs, and AWS infrastructure managed via Terraform.

---

## Architecture Overview

```
┌─────────────────────────────────────────────────────────────────────┐
│                            AWS Cloud                                │
│                                                                     │
│  ┌────────────────────────────────────────────────────────────────┐ │
│  │                        EKS Cluster (cog)                       │ │
│  │                                                                │ │
│  │  auth-service    accounts-service   admin-service              │ │
│  │  :5010           :5020              :5030                      │ │
│  │                                                                │ │
│  │  alerts-service  betting-service    lottery-service            │ │
│  │  :5040 (SignalR) :5050              :5060                      │ │
│  │                                                                │ │
│  │  reports-service casino-service                                │ │
│  │  :5070           :5080                                         │ │
│  └────────────────────────────────────────────────────────────────┘ │
│                                                                     │
│  ┌────────────────────────────────────────────────────────────────┐ │
│  │              S3 + CloudFront (React SPAs)                      │ │
│  │                                                                │ │
│  │  betting-ui   accounts-ui   admin-ui                           │ │
│  │  lottery-ui   reports-ui    casino-ui                          │ │
│  └────────────────────────────────────────────────────────────────┘ │
│                                                                     │
│  RDS SQL Server  ·  ElastiCache Redis  ·  ALB  ·  API Gateway      │
└─────────────────────────────────────────────────────────────────────┘
```

Ports shown are the local development ports (`src/Properties/launchSettings.json`).

---

## Services

| Service | Dev port | Dev database | Description | Replaces |
|---|---|---|---|---|
| [auth-service](auth-service/) | 5010 | `COGDB_Auth` | JWT auth, refresh tokens, user management | Delphi session + BitPermission bitmask |
| [accounts-service](accounts-service/) | 5020 | `CogAccounts` | Customers, transactions, agent hierarchy; owns customers and agents (directory API read by betting-service); provisions logins into auth | Accounts desktop + ASP accounts pages |
| [admin-service](admin-service/) | 5030 | `COGDB_Admin` | Users, roles, system config, audit log | Admin + LoginsRoles desktops |
| [alerts-service](alerts-service/) | 5040 | `COGDB_Alerts` | Real-time alerts via SignalR + Redis | Node.js InstantAction (Socket.IO) |
| [betting-service](betting-service/) | 5050 | `COGDB_Betting` | Wagers, games, lines, sports | BetMaker desktop + Cog-web-betting |
| [lottery-service](lottery-service/) | 5060 | `CogLottery` | Pick3/Pick4 lottery tickets | Lottery WebForms app |
| [reports-service](reports-service/) | 5070 | `COGDB` (legacy) | Wager/transaction/agent reports over the legacy COGDB stored procedures | WebReports WebForms app |
| [casino-service](casino-service/) | 5080 | `COGDB_Casino` | Live Dealer wallet: register, session, deposit/withdraw | `Cog-web-betting/crazyhorse/` |

## Front-end Apps

| App | Dev port | Talks to | Description | Replaces |
|---|---|---|---|---|
| [betting-ui](betting-ui/) | 5173 | auth, betting, alerts | Sport → Game/Line → Wager → Confirmation flow | Cog-web-betting ASP pages + BetMaker desktop |
| [accounts-ui](accounts-ui/) | 5174 | auth, accounts | Customer account dashboard, transactions, agents | Accounts desktop + ASP account pages |
| [admin-ui](admin-ui/) | 5175 | auth, admin | User/role management, system config | Admin + LoginsRoles desktops |
| [lottery-ui](lottery-ui/) | 5176 | lottery | Pick3/Pick4 ticket purchase | Lottery WebForms |
| [reports-ui](reports-ui/) | 5177 | reports | Wager/transaction/agent reports | WebReports WebForms |
| [casino-ui](casino-ui/) | 5178 | auth, casino | Live Dealer balance, chip transfer, lobby launch | crazyhorse Classic ASP pages |

Each app's Vite dev server proxies `/api/*` to its backend(s); see `vite.config.ts`.

## Shared

| Package | Description |
|---|---|
| [shared/domain](shared/domain/) | `Cog.Domain`: C# entity classes shared across services |
| [shared/ui-components](shared/ui-components/) | Shared React components |
| [database](database/) | DDL scripts, reference seed data, and E2E fixtures |
| [scripts/e2e](scripts/e2e/) | Local/CI scripts to start the backend and seed E2E fixtures |
| [terraform](terraform/) | AWS infrastructure-as-code (EKS, RDS, Redis, ALB, S3/CloudFront) |

---

## Technology Stack

| Layer | Technology |
|---|---|
| Backend | .NET 10, ASP.NET Core Web API |
| Real-time | ASP.NET Core SignalR + Redis backplane |
| Frontend | React 18, TypeScript (strict), Vite, Tailwind |
| Auth | JWT (15 min) + refresh tokens in Redis (7 days) |
| ORM | Entity Framework Core 10 (reports-service: raw ADO.NET over legacy procs) |
| Database | SQL Server 2022 (RDS on AWS, Docker for dev) |
| Cache / PubSub | Redis 7 (ElastiCache on AWS, Docker for dev) |
| Logging | Serilog → CloudWatch Logs |
| Tracing | OpenTelemetry → AWS X-Ray |
| Container | Docker (multi-stage builds, non-root user) |
| Orchestration | Kubernetes on EKS via Terraform |
| CI/CD | GitHub Actions |
| Unit tests | xUnit (.NET), Vitest (TypeScript) |
| Integration tests | xUnit + Testcontainers (SQL Server + Redis) |
| E2E tests | Playwright |

---

## Prerequisites

| Tool | Version | Needed for | Install (Windows) |
|---|---|---|---|
| .NET SDK | 10.0.x | Backend build/run/tests | `winget install Microsoft.DotNet.SDK.10` |
| Node.js | 24 LTS (20+ works) | Frontend apps, E2E scripts | `winget install OpenJS.NodeJS.LTS` |
| Docker | any recent (Docker Desktop or Rancher Desktop) | SQL Server/Redis containers, Testcontainers | `winget install SUSE.RancherDesktop` |
| Playwright browsers | per app | E2E tests | `npx playwright install chromium` (in each UI) |
| Terraform | 1.6+ | Infrastructure | `winget install Hashicorp.Terraform` |
| AWS CLI | v2 | Deploy, ECR, EKS | `winget install Amazon.AWSCLI` |
| kubectl | 1.30+ | EKS interaction | `winget install Kubernetes.kubectl` |
| sqlcmd | optional | Running SQL scripts from the host | `winget install Microsoft.Sqlcmd` |
| GitHub CLI | optional | PRs, CI runs | `winget install GitHub.cli` |

The E2E seed script runs `sqlcmd` *inside* the SQL Server container, so a host `sqlcmd` is not required for it.

---

## Quick Start: Everything in Docker (demo)

```bash
docker compose up -d --build     # SQL Server, Redis, all services, all UIs, seed data
```

Then open http://localhost:15173 (betting), 15174 (accounts), 15175 (admin), 15176 (lottery),
15177 (reports) or 15178 (casino); the demo's ports are 10000 above the dev ports below.
Logins, ports and notes: [demo/README.md](demo/README.md).

## Quick Start: Local Development

### 1. Start dependencies

The services' `appsettings.Development.json` files expect `sa` / `YourStrong!Passw0rd` on `localhost,1433` and Redis on `localhost:6379`.

```bash
docker run -d --name cog-sql \
  -e ACCEPT_EULA=Y -e 'MSSQL_SA_PASSWORD=YourStrong!Passw0rd' \
  -p 1433:1433 \
  mcr.microsoft.com/mssql/server:2022-latest

docker run -d --name cog-redis -p 6379:6379 redis:7-alpine
```

After a reboot just run `docker start cog-sql cog-redis`.

### 2. Databases

You do not need to create databases by hand. In `Development`, every EF-based service creates its own database and applies its migrations on startup. auth-service's migrations seed the system roles, and Development start-up creates the `admin` / `Admin123!` user (only Development has it).

reports-service is the exception: it queries the **legacy 2014 `COGDB`** schema. For local work, either point it at a real legacy database or create the minimal stand-in with `database/seed/e2e/01_reports_legacy_compat.sql` (the seed script below does this for you).

The explicit DDL in [database/migrations](database/) remains available for reviews and for environments where EF migrations can't run. See [database/README.md](database/README.md).

### 3. Start backend services

One command starts the services in Development mode, each on its dev port, with logs in `.e2e-logs/<service>.log`. Ctrl+C stops all of them.

```bash
node scripts/e2e/start-services.mjs                    # auth accounts admin alerts betting lottery reports
node scripts/e2e/start-services.mjs auth casino        # or pick specific services
```

Or run one service on its own: `cd auth-service/src && dotnet run`.

> **Windows port notes:** Windows' Connected Devices Platform service (`svchost`) listens on `0.0.0.0:5040`, so alerts-service ends up bound only to `[::1]:5040`. This works through the Vite proxy; stop `CDPSvc` if you see connection errors to alerts. Port 5060 (lottery-service) is on the browser/`fetch()` "unsafe ports" list. Browsers reach it only via lottery-ui's Vite proxy, and Node scripts must use `node:http` rather than `fetch()`.

### 4. Seed development / E2E data

```bash
node scripts/e2e/seed.mjs
```

The script waits for the services and is idempotent. It creates:

| Fixture | Where | Login |
|---|---|---|
| `agent1` (MasterAgent) | accounts + auth + betting | `agent1` / `P@ssw0rd!` |
| `seedcust1` (customer, $1,000 credit) | accounts + betting + auth (`CustomerWeb`) | `seedcust1` / `P@ssw0rd!` |
| Cowboys @ Eagles, spread −3.5 / −110 | betting | — |
| NFL/NBA/... sport types | betting (`database/seed/06_betting_sport_types.sql`) | — |
| Pick 3 / Pick 4 drawings for the next 7 days | lottery (`database/seed/04_lottery_games.sql`) | — |
| Legacy `COGDB` stand-in + report rows | reports (`database/seed/e2e/01_reports_legacy_compat.sql`) | — |
| `admin` | auth (Development start-up only) | `admin` / `Admin123!` |

Cross-service fixtures are created through the services' own APIs, so password hashing and provisioning behave as in production. Lottery drawings are a rolling 7-day window, so re-run the script if the stack has been idle for a week.

Environment overrides: `SQL_CONTAINER` (default `cog-sql`), `SA_PASSWORD`, `SQLCMD`, `AUTH_URL`/`ACCOUNTS_URL`/`BETTING_URL`/`LOTTERY_URL`, `SKIP_SQL=1`.

### 5. Start frontend apps

```bash
cd betting-ui   && npm install && npm run dev   # http://localhost:5173
cd accounts-ui  && npm install && npm run dev   # http://localhost:5174
cd admin-ui     && npm install && npm run dev   # http://localhost:5175
cd lottery-ui   && npm install && npm run dev   # http://localhost:5176
cd reports-ui   && npm install && npm run dev   # http://localhost:5177
cd casino-ui    && npm install && npm run dev   # http://localhost:5178
```

lottery-ui and reports-ui have no login page; they read a JWT from `localStorage.accessToken` (SSO from a sibling app is assumed).

> **casino-service** dev config points at the **real external Live Dealer vendor** (`https://ittds.newland.cr`). Don't run deposit/withdraw flows locally without a sanctioned test account.

---

## Running All Tests

### Backend unit + integration tests (integration tests need Docker)
```bash
for sln in */*.sln; do dotnet test "$sln"; done
```
Integration tests use Testcontainers, which starts throwaway SQL Server + Redis containers. They don't touch `cog-sql`.

The shared library has its own suite: `dotnet test shared/service-defaults/Cog.ServiceDefaults.sln`.

**Running .NET tests in a container.** If the host blocks freshly built assemblies (Windows
Smart App Control does this to test DLLs and to `dotnet-ef`), or has no .NET SDK, run a
service's tests inside the .NET 10 SDK image instead:
```bash
scripts/dotnet-test-in-container.sh accounts-service                        # unit tests only
INCLUDE_INTEGRATION=1 scripts/dotnet-test-in-container.sh accounts-service  # + Testcontainers
scripts/dotnet-test-in-container.sh shared/service-defaults
```
The script copies the service and `shared/` into the container (no `bin`/`obj`/`node_modules`)
and caches NuGet packages in the `cog-nuget` Docker volume.

**Coverage gate.** coverlet writes Cobertura reports but never fails a build, so CI runs
`scripts/check-coverage.py` after the tests. It merges the reports and fails below 90% line
or branch coverage, listing the weakest files. Do the same locally:
```bash
dotnet test shared/service-defaults/Cog.ServiceDefaults.sln \
  --settings shared/service-defaults/coverage.runsettings \
  --collect:"XPlat Code Coverage" --results-directory coverage
python3 scripts/check-coverage.py --min-line 90 --min-branch 90 "coverage/**/coverage.cobertura.xml"
```
The shared libraries use their own settings (`shared/service-defaults/coverage.runsettings`, `shared/domain/tests/coverage.runsettings`); services use the root
`coverage.runsettings`, which also leaves out the shared assemblies (they have their own gate) and EF
migrations. Both exclude generated code (`obj/`, `[GeneratedCode]`). Services gated so far: auth, betting, accounts, admin, alerts, lottery, reports, casino.

### Frontend unit tests
```bash
for ui in *-ui shared/ui-components; do (cd "$ui" && npm test); done
```

### E2E tests (Playwright)
Requires steps 1, 3 and 4 above (dependencies running, services started, fixtures seeded). Playwright starts each app's Vite dev server itself.

```bash
for ui in accounts betting admin lottery reports; do (cd "$ui-ui" && npx playwright test); done
```

casino-ui has no E2E suite yet; it needs a local stub for the Live Dealer vendor first.

To run against a throwaway database instead of your dev one:
```bash
docker run -d --name cog-sql-e2e -e ACCEPT_EULA=Y -e 'MSSQL_SA_PASSWORD=YourStrong!Passw0rd' \
  -p 14330:1433 mcr.microsoft.com/mssql/server:2022-latest
SQL_SERVER=localhost,14330 node scripts/e2e/start-services.mjs   # terminal 1
SQL_CONTAINER=cog-sql-e2e node scripts/e2e/seed.mjs               # terminal 2
```

---

## CI/CD

The repository root is this `modernization/` folder; workflow paths are relative to it.

| Workflow | File | Trigger | What it does |
|---|---|---|---|
| .NET services | `.github/workflows/dotnet-services.yml` | Push to main/develop (changed services), all PRs | Build + unit/integration tests; on `main`: push image to ECR, deploy to EKS dev |
| Frontend apps | `.github/workflows/frontend-apps.yml` | Push to main/develop (changed apps), all PRs | Type-check, lint, unit tests, build; on `main`: sync to S3 + CloudFront invalidation |
| E2E | `.github/workflows/e2e.yml` | PRs, push to main, manual | SQL Server + Redis service containers → start services → `seed.mjs` → Playwright for 5 UIs; uploads reports/logs on failure |
| Terraform | `.github/workflows/terraform.yml` | Push/PR touching `terraform/**` | Validate + plan (dev, staging); apply dev on `main` |

---

## Deployment

See [terraform/README.md](terraform/README.md) for full deployment instructions.

```bash
# Deploy to staging
cd terraform/environments/staging
terraform init
terraform plan -out=tfplan
terraform apply tfplan

# Deploy to prod
cd ../prod
terraform plan -out=tfplan
terraform apply tfplan
```

Docker images are built and pushed to ECR by GitHub Actions. The EKS deployment uses image tags from the CI pipeline.

> casino-service / casino-ui are not yet wired into Terraform or the deploy jobs.

**Images.** Every service Dockerfile builds from the repository root (so `shared/` is in the
context) on the .NET 10 SDK/runtime images, and runs as the image's non-root `app` user
(UID 1654). Build one locally with `docker build -f accounts-service/Dockerfile -t cog/accounts-service .`.
CI builds all eight images on every PR that touches a Dockerfile, a project file or `shared/`.

**Cluster prerequisites created by Terraform** (`modules/k8s-secrets`): the `cog` namespace
(Pod Security Standard `restricted`) and the `cog-jwt-secret` secret, generated once and kept in
Secrets Manager as `cog-<env>-jwt-secret`, and the `cog-admin-config-key` secret (admin-service's
key for encrypted settings, kept as `cog-<env>-admin-config-key`). The database secret `cog-db-secret` is still created
by hand.

**EKS API access.** The API endpoint is private unless you list CIDRs in
`eks_public_access_cidrs` (e.g. your VPN egress). `0.0.0.0/0` is rejected. The deploy jobs run
`kubectl` from GitHub-hosted runners, so they need either a self-hosted runner inside the VPC or
the runner egress range in that list.

---

## Project Structure

```
modernization/
├── auth-service/           # JWT auth (.NET 10)
├── accounts-service/       # Customers, transactions, agents (.NET 10)
├── accounts-ui/            # Account management SPA (React/TS)
├── admin-service/          # Users, roles, config (.NET 10)
├── admin-ui/               # Admin SPA (React/TS)
├── alerts-service/         # SignalR real-time alerts (.NET 10)
├── betting-service/        # Wagers, games, lines (.NET 10)
├── betting-ui/             # Web betting SPA (React/TS)
├── casino-service/         # Live Dealer wallet (.NET 10)
├── casino-ui/              # Live Dealer SPA (React/TS)
├── lottery-service/        # Pick3/Pick4 lottery (.NET 10)
├── lottery-ui/             # Lottery SPA (React/TS)
├── reports-service/        # Reporting API over legacy COGDB (.NET 10)
├── reports-ui/             # Reports dashboard SPA (React/TS)
├── shared/
│   ├── domain/             # Cog.Domain shared entity library
│   └── ui-components/      # Shared React components
├── database/
│   ├── migrations/         # Per-service DDL scripts
│   └── seed/               # Reference data scripts
│       └── e2e/            # Dev/CI-only fixtures (legacy COGDB stand-in)
├── scripts/
│   └── e2e/                # start-services.mjs, seed.mjs
└── terraform/
    ├── modules/            # Reusable Terraform modules
    └── environments/       # dev / staging / prod configs
```

Each .NET service follows the same layout:
```
{service}/
├── src/
│   ├── Controllers/        # ASP.NET Core controllers
│   ├── Services/           # Business logic
│   ├── Data/               # DbContext + repositories
│   ├── Entities/           # EF Core entity models
│   ├── Models/             # Request/response DTOs
│   ├── Migrations/         # EF Core migrations
│   └── Program.cs          # Host setup + DI
├── tests/
│   ├── Unit/               # xUnit unit tests
│   └── Integration/        # Testcontainers integration tests
├── Dockerfile
├── k8s/                    # Kubernetes manifests
└── {Service}.sln
```

Each React app follows the same layout:
```
{app}/
├── src/
│   ├── api/                # Axios API client functions
│   ├── components/         # Shared UI components
│   ├── pages/              # Route-level page components
│   ├── stores/             # Zustand state stores
│   ├── types/              # TypeScript type definitions
│   └── test/               # Vitest test setup
├── e2e/                    # Playwright E2E specs
├── playwright.config.ts
├── vite.config.ts
└── package.json
```

---

## Security Notes

### Security model (after the December 2026 code review)

- **Who is calling.** Every service reads the caller from the token through
  `Cog.ServiceDefaults.Security.CogPrincipal`: user id, login, `user_type` and `domain_id`.
  `domain_id` is a customer id only when `user_type` is Customer, and an agent id only when it
  is Agent, so one kind of id can never be used as the other.
- **What they may see.** Agents are limited to their own agent hierarchy, customers to their own
  data. Admins and internal services (role `Service`) are unrestricted. Each service enforces
  this in its own access service (accounts `AccountAccessService`, betting `BettingAccessService`,
  reports `ReportAccessService`, alerts per-agent hub groups).
- **Service-to-service calls** carry a short-lived token that the calling service signs itself
  (`IServiceTokenProvider` + `ServiceTokenHandler`, role `Service`). No service stores another
  service's admin password.
- **Money moves only in accounts-service.** betting, lottery and casino call the ledger API
  (`/api/ledger`, role `Service` only) through `IAccountsLedgerClient`. Each call carries an
  idempotency reference, so retries never double-charge; balance writes use optimistic
  concurrency. See [accounts-service/README.md](accounts-service/README.md#ledger-api).
- **Audit fields** (`CreatedBy`, `UpdatedBy`, ...) are stamped from the token by
  `AuditStampingFilter`, never taken from the request body.
- **Paging** is capped by `PageRequest.Normalize` (page ≥ 1, size 1–200).
- **No signing key in base config.** `appsettings.json` has no `Jwt:SecretKey`. Outside
  Development a service refuses to start without a real key (`JwtSigningKeyGuard`).
- **Browser storage.** The UIs keep tokens in `sessionStorage` (one tab, cleared when the browser
  closes), not `localStorage`. CloudFront adds CSP, HSTS, `X-Frame-Options: DENY`,
  `nosniff` and a referrer policy to every response.
- **Containers** run as non-root with a read-only root filesystem, no privilege escalation and
  all capabilities dropped; `/app/logs` and `/tmp` are `emptyDir` volumes.

Still open: refresh tokens should move to an `HttpOnly` cookie issued by auth-service, and
betting-service still keeps its own copies of Customer/Agent (see SESSION_NOTES, finding #20).

### Other notes

- The `appsettings.Development.json` files use relaxed settings (e.g., `TrustServerCertificate=True`, a well-known `sa` password) for local dev only.
- The E2E fixture passwords (`P@ssw0rd!`, `Admin123!`) are for dev/CI only. Never run `scripts/e2e/seed.mjs` against a shared or production environment.
- CORS origins are explicitly configured per service. Don't use a wildcard (`*`) in production.

### JWT Secret Key Setup

All services share a single JWT secret: auth-service **signs** tokens, and every other service **validates** them. They must all use the same key.

**Generate a key (run once, share across all services):**
```powershell
[Convert]::ToBase64String((1..32 | ForEach-Object { [byte](Get-Random -Max 256) }))
```

**Configure for local dev**: add this to each service's `appsettings.Development.json`:
```json
{
  "Jwt": {
    "SecretKey": "6UZhMYYN1EqSmi7rtNvpRBS46WsNbVuYZwXzNft7h8c="
  }
}
```
The value above is the shared dev key already committed to `appsettings.Development.json` in each service. **Generate a new one for production.**

**Production**: Terraform (`modules/k8s-secrets`) generates the key, stores it in Secrets Manager as `cog-<env>-jwt-secret` and writes it to the `cog-jwt-secret` Kubernetes secret, which every deployment injects as `Jwt__SecretKey`. Tests set the dev key explicitly (`UseSetting("Jwt:SecretKey", JwtSigningKeyGuard.DevelopmentSigningKey)`).

> Local dev requires SQL auth (`User Id=sa;Password=...`). Windows Authentication (`Trusted_Connection=True`) fails on localhost with SSPI errors.
