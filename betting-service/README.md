# betting-service

Core revenue path service for the COG platform. Manages wager creation, game/line management, and sports data. Replaces the BetMaker Delphi desktop client, the Cog-web-betting Classic ASP pages, and the LinesManager desktop.

**Port:** `5050` (http) / `5051` (https)  
**Database:** `COGDB_Betting` (SQL Server)  
**Cache:** Redis (odds cache, idempotency)

---

## Staff roles

Staff (Employee logins) are authorized by the permissions auth-service gives their role, not by
role name (`src/Authorization/BettingPolicies.cs`, `BettingScope`), and act on any customer and
agent. An Employee that also holds an agent or customer role gets no staff rights.

| Permission | What staff with it may do | Staff roles holding it by default |
|---|---|---|
| `Wagers.Create` | Open any customer and post its wagers (legacy BetMaker); `placedBy` records the writer | TicketWriter, SuperAdmin |
| `Wagers.Read` | See any customer's wagers and any agent's pending and graded lists; place and cancel nothing | TicketWriter, Supervisor, ReadOnly, AgentManager, LinesMaker, SuperAdmin |
| `Wagers.Cancel` | Cancel any pending wager (legacy "Delete Wagers") | SuperAdmin |
| `Wagers.Grade` | Grade games, re-send settlements | SuperAdmin |
| `Lines.Write` | Set spreads, moneylines and totals (legacy "Set and Change Lines") | LinesMaker, SuperAdmin |
| `Lines.Shade` | Set and remove any agent's shades | LinesMaker, SuperAdmin |
| `Lines.Read` | See any agent's offered lines | most staff roles |

Setting up games, periods, sports and teasers stays with LinesManager and Admin: legacy kept
"Setup Games" and "Grade Game" apart from "Set and Change Lines", and no permission names them.
Agent and customer tokens carry permissions too (an agent's `Wagers.Cancel`, a customer's
`Wagers.Read`), but those stay within their own tree or account.

## API Endpoints

### Wagers

| Method | Route | Auth | Description |
|---|---|---|---|
| `GET` | `/api/wagers?customerId=` | Bearer (the customer itself, its agents, wager viewers, Admin) | A customer's wagers, newest first. `status=open` (pending) or `settled` (won, lost, push, no action); `from` (inclusive) and `to` (exclusive), ISO 8601 with an offset, filter settled wagers by when they were graded and the others by when they were placed. `to` not after `from` is a 400. Wager times are returned in UTC (`Z`) |
| `POST` | `/api/wagers` | Bearer (the customer, its agents, staff with `Wagers.Create`, Admin) | Create a new wager; `placedBy` records the login that placed it |
| `POST` | `/api/wagers/quote` | Bearer | The prices (customer's agent shade included) and to-win that placing the same wager now would accept; places nothing, same checks and errors as placing |
| `GET` | `/api/wagers/{id}` | Bearer | Get wager detail |
| `DELETE` | `/api/wagers/{id}` | Bearer (the customer's agents, staff with `Wagers.Cancel`, Admin) | Cancel a pending wager (a customer, a ticket writer or another wager viewer gets 403) |

### Agent reports

| Method | Path | Auth | Description |
|---|---|---|---|
| `GET` | `/api/agent-reports/weekly-figures?from=&to=&timeZone=` | Bearer (agents, for their subtree; wager viewers and Admin, for any agent) | Legacy **Weekly Figures** (`AgICCustDailyFigure.asp`): each player's result per day, payout less stake, by when the bets were graded. Days are counted in `timeZone` (IANA, e.g. `America/New_York`; default `UTC`). `from` is inclusive and `to` exclusive, at most 31 days. Also shows what each player's open bets risk now. `agentId` narrows it to that agent and the agents under it (404 for an unknown agent); without it, an agent sees its whole subtree, and staff see every player. Bets are added up in SQL per quarter hour of grading, then put into local days, so every zone's days come out exact and a month of a whole book stays small A player login gets 403; a bad period or zone gets 400; 503 when accounts-service, which decides who sees which agent, is down |
| `GET` | `/api/agent-reports/position?agentId=&sportTypeId=` | Bearer (same as weekly figures) | Legacy **Agent Position by game** (`AgICPositionNew.asp`): every game with open bets, in start order, per period, market and side (away/home, or over/under: both sides always listed). Each side has its straight bets' count, risk and to-win; `agentIfWins`, the agent's result on that market's straights if the side wins (the other side's stakes less this side's winnings, positive for the agent); and how many open parlay, teaser and if-bet/reverse legs ride on it. Only undecided legs of open bets count. `openBets` and `totalRisk` cover every open bet with a leg on the board (a three-leg parlay is one bet). `sportTypeId` narrows it to one sport; `agentId` works as for weekly figures. Added up in SQL per period, market, side and kind of bet |

### Customers

Opening a customer to take a wager for (legacy BetMaker). A customer finds itself, an agent its own
customers, staff with `Wagers.Create` or `Wagers.Read` (to place, or only to review) and Admin any
customer. Any other customer answers 404, so ids and logins cannot be probed.

| Method | Route | Auth | Description |
|---|---|---|---|
| `GET` | `/api/customers/{customerId}` | Bearer | `{ id, loginName, agentId, status, canWager }` |
| `GET` | `/api/customers/lookup?login=` | Bearer | The same, by login (case-insensitive; 400 when empty) |

### Games

| Method | Route | Auth | Description |
|---|---|---|---|
| `GET` | `/api/games` | Bearer | List games (filterable by sport, date and `status`; without `status`, only upcoming and in-progress games) |
| `GET` | `/api/games/{id}` | Bearer | Get game with periods and current lines |
| `GET` | `/api/games/{id}/lines` | Bearer | Get all lines for a game |
| `POST` | `/api/games` | LinesManager, Admin | Create a game with its periods |
| `PUT` | `/api/games/{id}` | LinesManager, Admin | Edit a game: 409 `INVALID_STATE` once it is Final or Cancelled |
| `PATCH` | `/api/games/{id}/status` | LinesManager, Admin | Change its status (409 `CONFLICT` when grading races with it) |
| `DELETE` | `/api/games/{id}` | Admin | Delete a game: 409 `INVALID_STATE` while it is in progress, 422 `HAS_WAGERS` once it has wagers (cancel it instead) |
| `POST` | `/api/games/{id}/periods` | LinesManager, Admin | Add a period: 409 `INVALID_STATE` once the game is Final or Cancelled |
| `DELETE` | `/api/games/{id}/periods/{periodId}` | LinesManager, Admin | Remove a period: 422 `HAS_WAGERS` once it has wagers |

Refusals are ProblemDetails, as everywhere in this service: the message as `title`, the error code as `detail`, and the HTTP status from one map (`Controllers/ErrorCodeResults.cs`). A state conflict is always `INVALID_STATE` (409).

### Lines

| Method | Route | Auth | Description |
|---|---|---|---|
| `GET` | `/api/lines/{gamePeriodId}` | Bearer | The posted lines for a period. `?agentId=` (LinesManager, Admin, staff with a `Lines.*` permission; an agent for itself and the agents below it; 403 otherwise): the lines that agent's customers are offered, with its shade or, without one, the nearest agent's above it (503 if accounts-service cannot say) |
| `PUT` | `/api/lines/{gamePeriodId}/spread` | LinesManager, Admin, staff with `Lines.Write` | Update spread line: `spread` in half points (at most 100 either way; 0 is a pick'em), `juice` an American price. 404 when the period does not exist; 409 `INVALID_STATE` once the game is Final, Cancelled or Postponed (lines move while it is Upcoming or InProgress) |
| `PUT` | `/api/lines/{gamePeriodId}/total` | LinesManager, Admin, staff with `Lines.Write` | Update total (over/under) line: `total` above 0 in half points, `overJuice` / `underJuice` American prices. 404 when the period does not exist; 409 `INVALID_STATE` once the game is Final, Cancelled or Postponed (lines move while it is Upcoming or InProgress) |
| `PUT` | `/api/lines/{gamePeriodId}/moneyline` | LinesManager, Admin, staff with `Lines.Write` | Update money line: `homeMoneyLine` / `awayMoneyLine` American prices (+100 and above or -100 and below; 0 or -50 are refused with 400). 404 when the period does not exist; 409 `INVALID_STATE` once the game is Final, Cancelled or Postponed (lines move while it is Upcoming or InProgress) |
| `POST` | `/api/lines/{gamePeriodId}/shade` | LinesManager, Admin, staff with `Lines.Shade`; MasterAgent, Agent for their own tree | Set an agent's shade: `spreadAdjustment` / `totalAdjustment` in half points (max 10), `homeMoneyLineAdjustment` / `awayMoneyLineAdjustment` in whole cents (max 100). 409 once the game is Final, Cancelled or Postponed |
| `GET` | `/api/lines/{gamePeriodId}/shade/{agentId}` | LinesManager, Admin, staff with `Lines.Shade`; MasterAgent, Agent for their own tree | The agent's own shade (404 when it has none of its own) |
| `DELETE` | `/api/lines/{gamePeriodId}/shade/{agentId}` | LinesManager, Admin, staff with `Lines.Shade`; MasterAgent, Agent for their own tree | Remove an agent's shade |

Agents shading their lines replaces the legacy agent site's "manage lines"
(`AgICPositionManageLines.asp` → COGLib `SetShadeAjax`), which only master agents and agents
(types M and A) could use; sub-agents get 403. Legacy also gated it by a per-agent `ShadeLines`
permission flag, which accounts-service does not carry: every master agent and agent may shade.
An agent's tree is its accounts-service subtree. Every shade change is logged with who made it.

### Teasers

| Method | Path | Roles | Description |
|---|---|---|---|
| `GET` | `/api/teasers` | Bearer | Every teaser not suspended, by name, whoever it is offered to; `?includeSuspended=true` (LinesManager, Admin; 403 otherwise) lists suspended ones too |
| `GET` | `/api/teasers/{id}` | Bearer | A teaser: tie rule, legs taken, points by sport and market, pay card |
| `POST` | `/api/teasers` | LinesManager, Admin | Set up a teaser. Points in half points up to 20, spreads and totals only; the pay card must price every leg count the teaser takes when all legs win (409 `DUPLICATE_NAME`, 400 `INVALID_SPORT`) |
| `PUT` | `/api/teasers/{id}/suspended` | LinesManager, Admin | `{ "suspended": true }` stops placing it; wagers already accepted keep their terms |
| `PUT` | `/api/teasers/{id}/base-offering` | LinesManager, Admin | `{ "baseOffering": false }` stops offering it to customers without a list of their own (new teasers are in the base offering unless `isBaseOffering: false`) |
| `GET` | `/api/customers/{customerId}/teasers` | Bearer (the customer, its agents, Admin) | What the customer can place: `hasOwnList`, `listedTeaserIds`, `offered` |
| `PUT` | `/api/customers/{customerId}/teasers` | Admin, the customer's agents | `{ "teaserIds": [..] }`: offer exactly these (an empty list offers none; 400 `UNKNOWN_TEASER`; a customer gets 403) |
| `DELETE` | `/api/customers/{customerId}/teasers` | Admin, the customer's agents | Remove the customer's list: it gets the base offering again |

### Sports

| Method | Route | Auth | Description |
|---|---|---|---|
| `GET` | `/api/sports` | Bearer | List all active sport types |

### Health

| Method | Route | Description |
|---|---|---|
| `GET` | `/health/live` | Liveness probe |
| `GET` | `/health/ready` | Readiness probe (checks DB + Redis) |

---

## Wager Types

| Type | Description |
|---|---|
| Straight | Single-game spread, total, or moneyline bet |
| Parlay | 2–15 legs; all legs must win; paid at the product of the legs' prices |
| Teaser | 2–15 spread or total legs, each moved in the bettor's favour by the teaser's points for its sport; paid at the teaser's pay card price, not the legs' odds (`teaserId`, see `GET /api/customers/{customerId}/teasers`) |
| If-Bet | 2–8 legs played in order, each risking the stake at its own straight price; a loss ends the chain, a push continues it only with `continueOnPush` |
| Reverse | 2–6 legs played as every ordered pair, n·(n−1) two-leg if-bets, each risking `riskAmount` (legacy action reverse). The wager risks and holds `riskAmount` × n·(n−1); its to-win is what every if-bet pays when all legs win. A push or no action continues an if-bet only with `continueOnPush` |
| ActionReverse | A reverse whose if-bets always continue on a push or no action |

---

## Configuration

`src/appsettings.json`:
```json
{
  "ConnectionStrings": {
    "DefaultConnection": "Server=localhost;Database=COGDB_Betting;...",
    "Redis": "localhost:6379"
  },
  "Jwt": {
    "SecretKey": "...",
    "Issuer": "cog-auth-service",
    "Audience": "cog-services",
    "AccessTokenExpiryMinutes": 15
  }
}
```

| Variable | Description |
|---|---|
| `ConnectionStrings__DefaultConnection` | SQL Server connection string |
| `ConnectionStrings__Redis` | Redis connection string |
| `Jwt__SecretKey` | Same key as auth-service (token validation only) |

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

### Prerequisites
- .NET 10 SDK
- SQL Server
- Redis

### Run
```bash
# Apply migrations
cd src
dotnet ef database update

# Start service
dotnet run --launch-profile http
# Listening on http://localhost:5050
```

### Database schema

Outside development, run the scripts in [database/migrations/betting-service](../database/migrations/betting-service/) in order with `sqlcmd -b -I` against `COGDB_Betting` (see [database/README.md](../database/README.md)).

- Each script is the idempotent script EF generates for one migration. It records itself in `__EFMigrationsHistory`, so the service treats it as applied. The sport types come with `001`; `seed/06_betting_sport_types.sql` then finds them present.
- A new migration needs its script: `dotnet ef migrations script <previous> <new> --idempotent`, saved as the next `NNN_<Name>.sql`. A test fails until the script is there and matches.
- The previous hand-written scripts stopped before finding #20: they kept betting's own agent and customer tables, a foreign key from `Wagers.CustomerId` to them (so wagers with accounts-service ids could not be stored) and no `Wagers.CustomerLoginName`, and they wrote no EF history. A database built from them has to be dropped and built again from these scripts.

### Ports

| Profile | URL |
|---|---|
| `http` | `http://localhost:5050` |
| `https` | `https://localhost:5051` |

### Swagger UI

Open `http://localhost:5050/swagger`.

To test protected endpoints:
1. Get a token from auth-service: `POST http://localhost:5010/api/auth/login` with `{ "loginName": "admin", "password": "Admin123!" }`
2. Copy **only** the `accessToken` value (the `eyJ...` string — do not include `refreshToken` or surrounding JSON)
3. Click **Authorize** in Swagger and paste just the token (no `Bearer ` prefix)

---

## Testing

504 tests. Run from `modernization/`:

```bash
# Unit tests only (no Docker)
dotnet test betting-service/BettingService.sln --filter "FullyQualifiedName!~Integration"
# Everything, including integration tests (Testcontainers starts SQL Server 2022 + Redis 7)
dotnet test betting-service/BettingService.sln
```

**Coverage gate.** CI fails below 90% line or branch coverage. The numbers leave out the shared
libraries, EF migrations and generated code (see `coverage.runsettings`). To check locally:

```bash
dotnet test betting-service/BettingService.sln --settings coverage.runsettings   --collect:"XPlat Code Coverage" --results-directory coverage
python3 scripts/check-coverage.py "coverage/**/coverage.cobertura.xml"
```

What the suites cover, beyond the happy paths:
- **Placement:**
  - pricing, shades and their inheritance;
  - idempotency, including two requests racing with one key;
  - refusals that hold nothing: unknown or duplicate legs, offline or started games, markets not offered, limits, credit, ledger rejection, accounts outages;
  - a failed save releases the hold.
- **Grading:**
  - unknown, final and cancelled games;
  - periods from another game, duplicate or missing scores;
  - teasers, if-bets and parlays;
  - concurrent grading;
  - settlement retries.
- **Lines and shades:**
  - closed games and missing periods change nothing;
  - access by role and agent tree;
  - unknown agents;
  - accounts outages.
- **Games:**
  - the `status` filter is applied before paging (every page is searched) and lists closed games too;
  - an unknown status is a 400;
  - an edit or status change that loses a race is a 409, not a silent overwrite.
- **Controllers:** every error code mapped to its status (`ErrorCodeResults`).
- **Startup:** Swagger only in Development, health endpoints.
- **SQL scripts:** one per migration, each matching what EF generates for it; running them twice on a new database, or the full idempotent script EF generates, leaves nothing to migrate (`SqlScriptsTests`).

---

## Docker

```bash
# Build from modernization/ root
docker build -f betting-service/Dockerfile -t cog/betting-service:local .

# Run
docker run -p 5050:8080 \
  -e ConnectionStrings__DefaultConnection="..." \
  -e ConnectionStrings__Redis="..." \
  -e Jwt__SecretKey="..." \
  cog/betting-service:local
```

---

## Kubernetes

Manifests in `k8s/`: deployment (2 replicas), NodePort service (node port 30050, the ALB target; see `terraform/README.md`), HPA (2–10 replicas).

---

## Known Issues

| Issue | Cause | Fix |
|---|---|---|
| `IDX10517 The signature key was not found` | .NET 10 JWT bearer defaults to `JsonWebTokenHandler`, which rejects tokens without a `kid` header | Fixed — `UseSecurityTokenValidators = true` in `AddJwtBearer` forces legacy `JwtSecurityTokenHandler` |
| `Cannot generate SSPI context` | `Trusted_Connection=True` fails on localhost SQL Server | Use SQL auth in `appsettings.Development.json`: `User ID=sa;Password=...` |

---

## Architecture Notes

- **Idempotency** — `POST /api/wagers` accepts an optional `IdempotencyKey` header. The same key within 24 hours returns the original response without a duplicate wager. Implemented via a filtered unique index on `Wagers.IdempotencyKey`.
- **Customers and agents come from accounts-service** (review finding #20, phase 2). `Wager.CustomerId` / `AgentId` and `LineShade.AgentId` are accounts-service ids; the wager also keeps `CustomerLoginName` as a snapshot. Placement reads the customer, its status and its wager limits from accounts-service's directory (`/api/directory`, client in `shared/service-defaults/src/Directory`, base URL `Services:AccountsService:BaseUrl`). Access to a customer's wagers (open, cancel, list by customer) follows the customer's **current** agent: an agent reaches every customer whose agent is in its accounts-service subtree, so when a customer moves, the new agent gains access and the old one loses it. The agent lists (pending/graded by agent) filter on `Wager.AgentId`, the agent that took the wager, which is what agent figures are based on. Placing a wager for a customer outside the caller's scope answers 404, the same as an unknown customer.
- **When accounts-service is down** (503 `ACCOUNTS_UNAVAILABLE`): placing a wager, everything an agent does, and listing a customer's wagers by `customerId` (which checks the customer exists). Still working: a customer reading its own wagers, and admins opening a wager by id or using the agent lists. Lookups are cached briefly by the directory client (customers 30 s, subtrees 60 s; `Services:AccountsService:Directory`).
- **Agent line shades** (legacy LinesManager shades, `LineShades`). A customer is offered its agent's lines: the posted line set plus the shade of the nearest agent, from the customer's agent up to its master agent, that has one on the line (accounts-service `GET /api/directory/agents/{id}/ancestry`, read at placement and cached 60 s). An agent's own shade applies whole and hides its parents' (shades are not added up); legacy copied an agent's shade setup down to its customers. If the agent tree cannot be read, placing and quoting answer 503 rather than price without the shade. The spread shade moves the home team's spread, the total shade the total, and a moneyline shade moves the price in cents across the gap between −100 and +100 (−105 moved +10 is +105); juice is not shaded. The wager records the shaded price and points (`LineAtTimeOfWager`, `PointsAtTimeOfWager`), so it is graded at the line the customer got. Customers of agents without a shade get the posted lines.
- **Grading** (`POST /api/games/{id}/grade`, Admin, LinesManager or staff with `Wagers.Grade`, one score per period). Each leg is graded against the points it was accepted at, `WagerItems.PointsAtTimeOfWager` (the home team's spread, or the total), never the game's current line, which can move after the wager. Spread: `home − away + spread`, > 0 home covers, < 0 away covers, 0 push. Total: combined score vs. the total. Moneyline: the winner; a tie pushes. A spread or total leg without recorded points is graded no action and its stake released. Straight: won pays risk + win, push returns the risk. Parlay: any loss loses; otherwise the risk plus `risk × (product of the winning legs' decimal odds − 1)`, rounded toward zero like the quote, and never more than the to-win accepted at placement (which the customer's maximum parlay payout may have capped); pushes and no-action legs drop out. Teaser: every leg is graded at its teased points, and the price comes from the pay card recorded with the wager (`Wagers.TeaserTerms`), not from the legs' odds; any loss loses; a leg on its number follows the teaser's tie rule (Push: it drops out and the smaller card pays; Win: it counts as won; Loss: the teaser loses); no-action legs drop out; with no card price for the legs left (a two-team teaser down to one leg) the stake is returned; never more than the to-win accepted; a teaser without recorded terms is no action. If-bet: the legs play in `LegNumber` order, each risking its own `RiskAmount` to win its `WinAmount`; a win plays the next leg, a loss ends the chain, a push or no-action leg continues only with `ContinueOnPush`; the result is the sum won minus the sum lost; the if-bet is settled as soon as its chain stops, and legs it never reached become no action. The request must account for **every period with a pending leg**, with its score or with `"noAction": true` for a period that was not played (an abandoned half: its legs are no action and their stakes are released); otherwise 422 `MISSING_SCORES` and nothing changes, because a graded game is final and cannot be graded again. Scores are required and never negative, and a no-action period takes none (400 `INVALID_SCORE`); a period scored twice is 400 `INVALID_PERIOD`. `Games.Status` is a concurrency token: when two requests grade the same game at once, only the first is saved and settled, and the other gets 409 `CONFLICT` (as does a game edit or status change that races with grading).
- **Wager limits:** none configured means no restriction; a maximum of 0 means no limit for that bet type. A parlay's to-win is capped at the customer's maximum parlay payout (legacy BetMaker rule), not refused. A reverse's stake on each if-bet is held to the if-bet maximum (`MaxIfBet`): accounts-service has no reverse limit of its own. Legacy per-customer reverse charts (`CustActionReverse`, which team counts a customer may reverse) have no equivalent yet.
- **Accounts-ids migration guard** — `20261205120000_AccountsServiceIds` refuses to run (SQL error 50020) while `Wagers` or `LineShades` hold rows with the old betting-service ids. On Development startup (the only place the service migrates itself), `Data/AccountsIdsMigrationGuard.cs` deletes those test rows first, with a warning. Rolling the migration back refuses too (50021) while rows exist. Dev and E2E databases are simply reseeded (`scripts/e2e/seed.mjs`).
- **No copies of customers or agents** (phase 3). Migration `20261205150000_DropAccountsCopies` drops `Agents`, `AgentPermissions`, `Customers`, `CustomerBalances`, `CustomerLimits` and the old `Transactions` table, and `/api/internal/*` provisioning is gone. The migration refuses (SQL error 50022) if the old `Transactions` table still has rows, since those were money movements.
- **Entities** live in `src/Entities` (`BettingService.Entities`): games, periods, lines, shades, sport types, teasers, wagers and audit. Only `Cog.Domain.Common` (result and paging types) comes from `shared/domain`.
- **Pricing** (`Services/WagerPricing.cs`, shared by placing and `POST /api/wagers/quote`): standard −110 juice (risk 110, win 100), parlays at the product of the legs' decimal odds, if-bets as the sum of each leg's straight win, teasers from their pay card. Every to-win is rounded toward zero to cents.
- **Teasers and if-bets (placement).** A teaser (`TeaserSpecs`, with `TeaserSportRules` and `TeaserPayCards`, legacy `TeaserSpecs` / `TeaserSportSpecs` / `TeaserPayCard`) must be offered to the customer (else 422 `TEASER_NOT_OFFERED`: unknown, suspended, or not on the customer's teasers) and take the number of legs placed (422 `TEASER_LEG_COUNT`); each leg's sport and market needs a rule (422 `TEASER_LEG_NOT_ALLOWED`). Each leg is priced at the customer's agent lines and its points are then teased (a spread or total needs its points, not a price: a leg on a market with no posted price is accepted with `LineAtTimeOfWager` null, since the teaser pays from its card; straights, parlays and if-bets still need the price): the home side's spread goes up by the teaser's points, the away side's down (home −7 teased 6 is home −1, or away +13), an over is teased down and an under up. The to-win is the pay card price for all legs winning, and the wager records the tie rule and the card for the number of legs picked (`Wagers.TeaserTerms`), so a later change to the teaser never reprices it. An if-bet's legs each risk the stake and win their straight price (`WagerItems.RiskAmount` / `WinAmount`, in `LegNumber` order); the to-win is their sum, and the hold is the stake, the most the chain can lose. **Teasers per customer** (`Services/TeaserOffering.cs`, legacy `CustTeaser` and `TeaserSpecs.BaseOfferingFlag`): a customer with its own list (`CustomerTeaserLists` / `CustomerTeasers`) is offered only the teasers on it, even none; a customer without one gets every teaser in the base offering (`TeaserSpecs.IsBaseOffering`). A suspended teaser is never offered. The same rule serves placement, quotes and `GET /api/customers/{customerId}/teasers`. Legacy `TeaserMaxPayout` (a per-customer cap on a teaser's to-win) has no accounts-service limit yet and is not applied. The teaser and if-bet maximums are accounts-service's `MaxTeaser` / `MaxIfBet`.
- **Real-time odds** — the `betting-ui` receives live odds updates via the `alerts-service` SignalR hub; `betting-service` publishes line change events to Redis.
- **Audit log** — every wager creation and cancellation is written to `AuditLogs` with before/after JSON snapshots.
- **Startup migrations (Development only)** — `Data/StartupMigrator.cs`. A model change without a migration, a migration guard refusing (5002x) or any other migration failure stops startup, rather than leaving the API running on a half-migrated schema. Only an unreachable SQL Server is logged and skipped, so the API can start without it. Deployed environments do not migrate at startup.
- **EF Core migrations** — run `dotnet ef migrations add <Name>` from `src/` to create new migrations. The model (`Data/Configurations`) and the snapshot describe exactly the schema the migrations build: `MigrationSnapshotTests` fails on any difference, and `PendingModelChangesWarning` is no longer ignored. The two finding #20 migrations were hand-written while the model still lacked configuration for most tables; that drift is fixed and the snapshot is EF-generated again.
