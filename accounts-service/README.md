# accounts-service

Customer account and financial transaction management service for the COG platform. Handles the agent hierarchy, customer profiles, credit limits, and transaction ledger. Replaces the Accounts Delphi desktop (56 forms) and the `Cog-web-betting/Accounts/` ASP pages.

**Port:** `5020` (http) / `5021` (https)  
**Database:** `CogAccounts` (SQL Server)

---

## Who may do what

Every route checks two things: a policy (`src/Authorization/AccountsPolicies.cs`) for the kind
of action, and `IAccountAccessService` for whose records the caller may touch.

| Caller | Records | Actions |
|---|---|---|
| Admin, internal services | every agent and customer | everything |
| MasterAgent / Agent / SubAgent | their own agent, the agents below it and their customers | by role (create agents and list all customers: Admin and MasterAgent) |
| Customer | its own account | read |
| Staff (Employee logins) | the whole book: any `Accounts.*` permission opens every customer, `Agents.*` or `Accounts.*` every agent | by the auth-service permissions of their role |

Staff permissions per action (the role is editable in admin-ui → Roles, so the permissions,
not the role name, decide):

| Action | Permission | Staff roles that hold it by default |
|---|---|---|
| Find and view customers, their transactions | `Accounts.Read` | Cashier, AgentManager, Supervisor, ReadOnly, TicketWriter, SuperAdmin |
| Post a deposit (Credit) by cash, wire, check or bank transfer | `Accounts.Deposit` | Cashier, AgentManager, SuperAdmin |
| Post a withdrawal (Debit) by the same means | `Accounts.Withdraw` | Cashier, AgentManager, SuperAdmin |
| Any other transaction type (free play, credit adjustment, reversal, correction), `customers/batch-transactions`, verify a transaction | `Accounts.Write` | AgentManager, SuperAdmin |
| Create and edit customers, limits, permissions, free play, comments; suspend; reassign to another agent | `Accounts.Write` | AgentManager, SuperAdmin |
| View agents, hierarchy, figures, position | `Agents.Read` or `Agents.Manage` | AgentManager, Supervisor, ReadOnly, SuperAdmin |
| Create (also top-level), edit, move, deactivate agents; calculate and confirm distributions | `Agents.Manage` | AgentManager, SuperAdmin |

A `POST /api/transactions/batch` is refused (403) when any line needs a permission the caller
lacks. Legacy equivalents (LoginsRoles `USecutityConst.pas`): "Enter Customer Transactions" is
the Cashier; the Customer Service VIP group (add/edit customers, edit transactions, makeup
figures, set up offices) is the AgentManager.

Agent and customer tokens also carry permission claims (an agent's `Accounts.Read`, a
customer's `Wagers.Read`); those never widen their hierarchy: only Employee tokens are staff.

---

## API Endpoints

### Customers

Every `{id}` route checks the caller's reach first (403 outside it). Writes need a manage policy.

| Method | Route | Description |
|---|---|---|
| `GET` | `/api/customers?search=&page=&pageSize=` | Search by login or alternate login, limited to the caller's hierarchy |
| `POST` | `/api/customers` | Create a customer under an agent in the caller's tree |
| `GET` | `/api/customers/{id}` | Customer with balance summary and hard credit limit |
| `GET` | `/api/customers/by-login/{loginName}` | Same, by login (404 also when it is outside the caller's reach) |
| `GET` | `/api/customers/by-agent/{agentId}` | An agent's own customers (paginated) |
| `PUT` | `/api/customers/{id}` | Update profile fields (only the fields sent) |
| `PUT` | `/api/customers/{id}/credit-limits` | Credit, wager and hard credit limits (capped by the agent maximum) |
| `POST` | `/api/customers/{id}/suspend` · `/activate` | Suspend / reactivate |
| `GET` `PUT` | `/api/customers/{id}/permissions` | Product permissions (created from defaults if missing) |
| `GET` `PUT` | `/api/customers/{id}/wager-limits` · `/casino-limits` | Wager and casino limits (a PUT changes only the fields sent) |
| `PUT` | `/api/customers/{id}/settle-figure` | Settle figure |
| `POST` | `/api/customers/{id}/agent` | Move to another agent (both ends must be in the caller's tree) |
| `GET` `POST` | `/api/customers/{id}/free-play` | Free-play history / award |
| `GET` `POST` | `/api/customers/{id}/comments` | Comments (customers see only those marked visible to them) |
| `POST` | `/api/customers/batch-transactions` | Credit/debit many customers: all lines are checked first, one bad line changes nothing |

### Transactions

| Method | Route | Description |
|---|---|---|
| `POST` | `/api/transactions` | Post a credit or debit (the caller's role decides which kinds) |
| `POST` | `/api/transactions/batch` | 1–200 lines, each reported separately; `stopOnFirstError` optional |
| `GET` | `/api/transactions/{id}` | One transaction (404 also when it is outside the caller's reach) |
| `GET` | `/api/transactions/by-customer/{customerId}` | A customer's transactions, newest first (paginated); `from` (inclusive) and `to` (exclusive) narrow them to a period, `excludeWagers=true` leaves out the wager settlements; 400 when `to` is not after `from` |
| `GET` | `/api/transactions/by-agent/{agentId}?from=&to=` | Legacy **Customer Transactions** (`AgTransactions.asp`): the non-wager transactions of every player under the agent and its sub-agents (by the player's agent now), newest first, 50 a page, with `totalCredits` / `totalDebits` over everything matched. `from` inclusive, `to` exclusive, at most 93 days. `customerId` keeps one player; `categories` is a comma-separated list of `Deposit` (credit by wire, cash, check or bank transfer), `Withdrawal` (the same as debits), `FreePlay` and `Adjustment` (credit, casino and manual adjustments, reversals); all when left out. Each row carries the player's and agent's login names and its category. 403 for an agent outside the caller's tree, 404 for an unknown agent, 400 for a bad period or category |
| `POST` | `/api/transactions/{id}/verify` | Mark verified (409 if already verified) |

### Balances

| Method | Route | Description |
|---|---|---|
| `GET` | `/api/customers/{id}/balance` | Credit limit, current balance and available credit |

### Agents

| Method | Route | Description |
|---|---|---|
| `GET` | `/api/agents` | Active agents in the caller's tree |
| `POST` | `/api/agents` | Create an agent (top-level needs Admin or `Agents.Manage`); provisions its auth login |
| `GET` `PUT` | `/api/agents/{id}` | Read / update (only the fields sent) |
| `GET` | `/api/agents/{id}/sub-agents` · `/hierarchy` · `/all-sub-agent-ids` | Direct children, full tree, every id in the subtree |
| `PUT` | `/api/agents/{id}/credit-limits` | Credit and wager maximums (capped by the parent's) |
| `POST` | `/api/agents/{id}/move` | New parent; never into its own subtree (`CIRCULAR_HIERARCHY`) |
| `POST` | `/api/agents/{id}/deactivate` | Refused while it has active customers or sub-agents (409) |
| `GET` | `/api/agents/position-summary` · `/{id}/position` | Balance totals per agent |
| `GET` | `/api/agents/{id}/figures?from=&to=` | Per-customer credits, debits, casino and free play (default: Monday to today) |
| `GET` | `/api/agents/{id}/makeup` | Current makeup (carried loss) |
| `GET` | `/api/agents/{id}/ip-report?days=7` | Legacy **IP Checker** (`AgIpReport.asp`): addresses the players under the agent and its sub-agents signed in from in the last `days` (1–28). With no other parameter, the addresses two or more of them shared (most players first); with `customerId`, every address that player used and who else used it; with `ip`, the players on that address. Each player shows its agent, sign-in count, first and last. Sign-ins come from auth-service's login history (`POST /api/login-history/customer-ips`, with this service's token, 5,000 players a call). 403 outside the caller's tree, 404 for an unknown agent or a player outside it, 400 for bad days or both filters, 503 when auth-service cannot be reached |
| `GET` | `/api/agents/{id}/distribution?weeksBack=` · `/distribution/{weekEnding}` | Settlement history / one week |
| `POST` | `/api/agents/{id}/distribution/{weekEnding}/calculate` · `/confirm` | Calculate (repeatable until confirmed) and confirm a week |

### Health

| Method | Route | Description |
|---|---|---|
| `GET` | `/health/live` | Liveness probe |
| `GET` | `/health/ready` | Readiness probe |

---

### Ledger API

The only way other services move customer money. Requires a **service token** (role `Service`);
user tokens get 403. Every request carries a `reference` that makes it idempotent: repeating a
call with the same reference returns the first result, and reusing a reference for a different
customer, kind or amount returns 409 `REFERENCE_CONFLICT`.

| Method | Route | Purpose |
|---|---|---|
| POST | `/api/ledger/holds` | Reserve funds (a wager's risk). Credit-checked. |
| POST | `/api/ledger/holds/{reference}/settle` | Settle a hold with the customer's net result (`netAmount`: +win, −loss, 0 push) |
| POST | `/api/ledger/holds/{reference}/release` | Cancel a hold and return the funds |
| POST | `/api/ledger/debits` | Immediate, credit-checked withdrawal (lottery tickets, casino deposits) |
| POST | `/api/ledger/credits` | Immediate deposit (casino withdrawals, refunds) |
| GET | `/api/ledger/{reference}` | Look up an operation |

Errors: 400 `INVALID_REQUEST`, 404 `NOT_FOUND`, 409 `REFERENCE_CONFLICT` / `INVALID_STATE`,
422 `INSUFFICIENT_CREDIT` / `CUSTOMER_INACTIVE`. Customers are identified by `customerId` or
`customerLoginName`.

Balance writes (ledger and `/api/transactions`) run in a transaction with optimistic concurrency
on `CustomerBalance.Version`, retried up to 10 times, so concurrent requests cannot overspend.
Callers use `IAccountsLedgerClient` from `shared/service-defaults`.

### Directory API

Read-only lookups for other services, so they don't keep their own copies of customers and
agents (finding #20). Service tokens only; user tokens get 403.

| Method | Route | Returns |
|---|---|---|
| GET | `/api/directory/customers/{id}` | `DirectoryCustomer`: id, loginName, agentId, status, `canWager`, wager limits |
| GET | `/api/directory/customers/by-login/{loginName}` | same |
| GET | `/api/directory/agents/{id}/subtree` | `DirectoryAgentSubtree`: the agent and every agent below it |
| GET | `/api/directory/agents/{id}/ancestry` | `DirectoryAgentAncestry`: the agent and every agent above it, nearest first (betting-service shade inheritance) |

`canWager` is true only when the customer is active and its status is `Active`.
`wagerLimits` is `null` when the customer has no limits configured (no restriction); in a
limits object, a maximum of `0` means **no limit** for that wager type, as in betting-service.

404 means the customer or agent doesn't exist. The body is a ProblemDetails whose `type` is
`urn:cog:directory:not-found`; the client treats any other 404 (wrong base URL, a proxy) as
`Unavailable`, not as "not found".

Callers use `IAccountsDirectoryClient` from `shared/service-defaults`
(`services.AddAccountsDirectoryClient(configuration)`). It caches successful lookups
(customers 30 s, subtrees and ancestries 60 s; configurable under `Services:AccountsService:Directory`), never
caches "not found" or failures, and reports an outage as `Unavailable` rather than guessing.
Callers should answer 503 in that case. Concurrent misses for the same key share one request.
Failures are counted on the `cog.directory.failures` metric (meter `Cog.Directory`) and logged at
Error at most once every 30 s (Debug otherwise), so an outage does not flood the log.

The subtree is read one level per query (only the subtree's rows), at most 64 levels deep; the ancestry one parent per query, also at most 64, stopping at a cycle or a missing parent.

## Transaction Types

| Code | Types |
|---|---|
| `Credit` | Cash, Wire, Check, BankTransfer, FreePlay, CreditAdjustment, ManualCorrection |
| `Debit` | Cash, Wire, Check, BankTransfer, WagerLoss, ManualCorrection |

Each transaction records the balance before and after, the agent who entered it, and an optional reference/description.

---

## Configuration

`src/appsettings.json`:
```json
{
  "ConnectionStrings": {
    "DefaultConnection": "Server=localhost;Database=COGDB_Accounts;..."
  },
  "Jwt": {
    "SecretKey": "CHANGE_ME_IN_PRODUCTION_USE_A_LONG_RANDOM_SECRET",
    "Issuer": "cog-auth-service",
    "Audience": "cog-services"
  }
}
```

| Variable | Description |
|---|---|
| `ConnectionStrings__DefaultConnection` | SQL Server connection string |
| `Jwt__SecretKey` | **Must match auth-service exactly** — this service validates tokens but does not sign them |

### JWT Secret Key

This service only **validates** tokens issued by auth-service. The `Jwt__SecretKey` must be identical to the one configured in auth-service.

**Local dev** — set in `appsettings.Development.json`:
```json
{
  "Jwt": {
    "SecretKey": "6UZhMYYN1EqSmi7rtNvpRBS46WsNbVuYZwXzNft7h8c="
  }
}
```

**Production** — inject as `Jwt__SecretKey` environment variable from AWS Secrets Manager (same secret as auth-service). Never commit real keys to source control.

---

## Local Development

```bash
# Start dependencies (if not already running)
docker run -d -e ACCEPT_EULA=Y -e "SA_PASSWORD=Dev_Password123!" \
  -p 1433:1433 --name cog-sql mcr.microsoft.com/mssql/server:2022-latest

cd src
dotnet ef database update
dotnet run --launch-profile http
# Listening on http://localhost:5020
```

### Database schema

Outside development, run the scripts in [database/migrations/accounts-service](../database/migrations/accounts-service/) in order with `sqlcmd -b -I` against `CogAccounts` (see [database/README.md](../database/README.md)).

- Each script is the idempotent script EF generates for one migration. It records itself in `__EFMigrationsHistory`, so the service treats it as applied.
- A new migration needs its script: `dotnet ef migrations script <previous> <new> --idempotent`, saved as the next `NNN_<Name>.sql`. A test fails until the script is there and matches.
- The previous hand-written `001_InitialCreate.sql` built other tables (`Agents`, `Customers`, `Transactions`, `FreePlays`), not the ones the service uses (`Agent`, `Customer`, `CustomerBalance`, `LedgerOperation` and the rest), and had no EF history. A database built from it can't be used: drop it and build it again from these scripts.
- The model has no changes outside the migrations, so start-up no longer ignores EF's `PendingModelChangesWarning`; a model change without its migration makes the script test fail.

### Ports

| Profile | URL |
|---|---|
| `http` | `http://localhost:5020` |
| `https` | `https://localhost:5021` |

### Swagger UI

Open `http://localhost:5020/swagger`.

To test protected endpoints:
1. Get a token from auth-service: `POST http://localhost:5010/api/auth/login` with `{ "loginName": "admin", "password": "Admin123!" }`
2. Copy **only** the `accessToken` value (the `eyJ...` string — do not include `refreshToken` or surrounding JSON)
3. Click **Authorize** in Swagger and paste just the token (no `Bearer ` prefix)

---

## Testing

529 tests. Run from `modernization/`:

```bash
# Unit tests only (no Docker)
dotnet test accounts-service/AccountsService.sln --filter "FullyQualifiedName!~Integration"
# Everything, including integration tests (Testcontainers starts SQL Server 2022)
dotnet test accounts-service/AccountsService.sln
```

**Coverage gate.** CI fails below 90% line or branch coverage. The numbers leave out the shared
libraries, EF migrations and generated code (see `coverage.runsettings`). To check locally:

```bash
dotnet test accounts-service/AccountsService.sln --settings coverage.runsettings --collect:"XPlat Code Coverage" --results-directory coverage
python3 scripts/check-coverage.py "coverage/**/coverage.cobertura.xml"
```

What the suites cover, beyond the happy paths:
- **Access:** every `{id}` route refuses callers outside their hierarchy before the service is called; look-ups by login or transaction id answer 404 alike for missing and foreign records.
- **Settlement:**
  - the week window (first and last instant, sub-agents' customers, other trees left out);
  - each commission type, makeup carried and paid off, a week that exactly clears it;
  - recalculation in place, confirm once, history order and limit.
- **Agents:** circular moves (self, child, grandchild), deactivation guards, credit maximums at and above the parent's.
- **Money paths:**
  - batch transactions are all-or-nothing on bad lines;
  - balance writes retry when another writer wins (and give up after the retry limit, without retrying other errors);
  - ledger validation at and past every limit, replays, reference reuse, hold states.
- **Races on SQL Server's unique indexes** (`ConcurrencyRaceIntegrationTests`): the same login, ledger reference or settlement week inserted by another request mid-flight.
- **Validation:** limits, free play, comments, settle figure, reassignment and batch bodies are refused with a 400 (negative amounts, more than 2 decimals, text longer than its column) instead of being stored or failing in SQL.
- **Controllers:** every error code mapped to its status.
- **SQL scripts:** one per migration, each matching what EF generates for it, and running them twice on a new database leaves nothing to migrate (`SqlScriptsTests`).

---

## Docker

```bash
# Build from modernization/ root
docker build -f accounts-service/Dockerfile -t cog/accounts-service:local .

docker run -p 5002:8080 \
  -e ConnectionStrings__DefaultConnection="..." \
  -e Jwt__Key="..." \
  cog/accounts-service:local
```

---

## Architecture Notes

- **Agent hierarchy** — agents form a self-referencing tree (`Agent.ParentAgentId`). Customers belong to a leaf agent. The `GetSubAgentHierarchy` query replaces the legacy `fn_GetSubAgentHierarchyByID` recursive CTE stored procedure, now expressed as an EF Core recursive query.
- **Balance invariant** — `CustomerBalance.CurrentBalance` is always updated atomically within the same transaction as the `CustomerTransaction` insert (EF Core `SaveChanges` wraps both in a DB transaction).
- **Soft deletes** — customers and agents set `IsActive = false`; they are excluded from queries but retained for audit purposes.
- **Column name overrides** — primary keys use legacy names (`idAgent`, `idCustomer`) to ease SQL-level migration validation against the original schema.
- **Request validation** — FluentValidation validators next to the request models (`Models/Requests/*Validator`) turn an invalid body into a 400 before the action runs; authorization runs first, so a caller without the right still gets 403. Agent and customer login names are 3-10 letters, digits, `.`, `_` or `-` (`AccountLoginNameRules`): 10 is the column width, 3 auth-service's minimum. Creating or updating an agent or customer also checks the enums, non-negative limits, a 0-100 commission rate and the name/e-mail/phone widths, so nothing reaches the database as a 500. Two creates racing for one login: the unique index refuses the second, answered as 409 `DUPLICATE_LOGIN`.
- **Free plays** — tracked separately in `CustomerBalance.FreePlayBalance`; free-play transactions use code `Credit` / type `FreePlay`.
