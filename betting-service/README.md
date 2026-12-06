# betting-service

Core revenue path service for the COG platform. Manages wager creation, game/line management, and sports data. Replaces the BetMaker Delphi desktop client, the Cog-web-betting Classic ASP pages, and the LinesManager desktop.

**Port:** `5050` (http) / `5051` (https)  
**Database:** `COGDB_Betting` (SQL Server)  
**Cache:** Redis (odds cache, idempotency)

---

## API Endpoints

### Wagers

| Method | Route | Auth | Description |
|---|---|---|---|
| `GET` | `/api/wagers` | Bearer | List wagers (filterable by customer, date, status) |
| `POST` | `/api/wagers` | Bearer | Create a new wager |
| `POST` | `/api/wagers/quote` | Bearer | The prices (customer's agent shade included) and to-win that placing the same wager now would accept; places nothing, same checks and errors as placing |
| `GET` | `/api/wagers/{id}` | Bearer | Get wager detail |
| `DELETE` | `/api/wagers/{id}` | Bearer | Cancel a pending wager |

### Games

| Method | Route | Auth | Description |
|---|---|---|---|
| `GET` | `/api/games` | Bearer | List games (filterable by sport, date) |
| `GET` | `/api/games/{id}` | Bearer | Get game with periods and current lines |
| `GET` | `/api/games/{id}/lines` | Bearer | Get all lines for a game |

### Lines

| Method | Route | Auth | Description |
|---|---|---|---|
| `GET` | `/api/lines/{gamePeriodId}` | Bearer | The posted lines for a period. `?agentId=` (LinesManager, Admin; 403 otherwise): the lines with that agent's shade applied |
| `PUT` | `/api/lines/{gamePeriodId}/spread` | LinesManager, Admin | Update spread line |
| `PUT` | `/api/lines/{gamePeriodId}/total` | LinesManager, Admin | Update total (over/under) line |
| `PUT` | `/api/lines/{gamePeriodId}/moneyline` | LinesManager, Admin | Update money line |
| `POST` | `/api/lines/{gamePeriodId}/shade` | LinesManager, Admin | Set an agent's shade: `spreadAdjustment` / `totalAdjustment` in half points (max 10), `homeMoneyLineAdjustment` / `awayMoneyLineAdjustment` in whole cents (max 100) |
| `DELETE` | `/api/lines/{gamePeriodId}/shade/{agentId}` | LinesManager, Admin | Remove an agent's shade |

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
| Parlay | 2–10 game accumulator; all legs must win |
| Teaser | Parlay with adjusted spreads/totals in the bettor's favour |
| If-Bet | Conditional straight bet — second leg only placed if first wins |
| Reverse | Two mirrored if-bets |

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

### Unit tests
```bash
dotnet test tests/ --filter "Category!=Integration"
```

### Integration tests (requires Docker)
```bash
dotnet test tests/
```

Key integration test coverage:
- Create wager — valid, idempotent (same `IdempotencyKey`), missing items
- Cancel wager — pending → cancelled, already-settled returns 409
- Get games with current lines
- Health endpoint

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

Manifests in `k8s/`: deployment (2 replicas), ClusterIP service, HPA (2–10 replicas).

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
- **Agent line shades** (legacy LinesManager shades, `LineShades`). A customer is offered its agent's lines: the posted line set plus the shade of the customer's agent in accounts-service at placement (no inheritance from parent agents). The spread shade moves the home team's spread, the total shade the total, and a moneyline shade moves the price in cents across the gap between −100 and +100 (−105 moved +10 is +105); juice is not shaded. The wager records the shaded price and points (`LineAtTimeOfWager`, `PointsAtTimeOfWager`), so it is graded at the line the customer got. Customers of agents without a shade get the posted lines.
- **Grading** (`POST /api/games/{id}/grade`, Admin or LinesManager, one score per period). Each leg is graded against the points it was accepted at, `WagerItems.PointsAtTimeOfWager` (the home team's spread, or the total), never the game's current line, which can move after the wager. Spread: `home − away + spread`, > 0 home covers, < 0 away covers, 0 push. Total: combined score vs. the total. Moneyline: the winner; a tie pushes. A spread or total leg without recorded points is graded no action and its stake released. Straight: won pays risk + win, push returns the risk. Parlay: any loss loses; otherwise the risk plus `risk × (product of the winning legs' decimal odds − 1)`, rounded toward zero like the quote, and never more than the to-win accepted at placement (which the customer's maximum parlay payout may have capped); pushes and no-action legs drop out. Teaser: every leg is graded at its teased points, and the price comes from the pay card recorded with the wager (`Wagers.TeaserTerms`), not from the legs' odds; any loss loses; a leg on its number follows the teaser's tie rule (Push: it drops out and the smaller card pays; Win: it counts as won; Loss: the teaser loses); no-action legs drop out; with no card price for the legs left (a two-team teaser down to one leg) the stake is returned; never more than the to-win accepted; a teaser without recorded terms is no action. If-bet: the legs play in `LegNumber` order, each risking its own `RiskAmount` to win its `WinAmount`; a win plays the next leg, a loss ends the chain, a push or no-action leg continues only with `ContinueOnPush`; the result is the sum won minus the sum lost; the if-bet is settled as soon as its chain stops, and legs it never reached become no action. Teasers and if-bets cannot be placed yet (no pricing); grading reads only what placement will record. The request must account for **every period with a pending leg**, with its score or with `"noAction": true` for a period that was not played (an abandoned half: its legs are no action and their stakes are released); otherwise 422 `MISSING_SCORES` and nothing changes, because a graded game is final and cannot be graded again. Scores are required and never negative, and a no-action period takes none (400 `INVALID_SCORE`); a period scored twice is 400 `INVALID_PERIOD`. `Games.Status` is a concurrency token: when two requests grade the same game at once, only the first is saved and settled, and the other gets 409 `CONFLICT` (as does a game edit or status change that races with grading).
- **Wager limits:** none configured means no restriction; a maximum of 0 means no limit for that bet type. A parlay's to-win is capped at the customer's maximum parlay payout (legacy BetMaker rule), not refused. Reverses have no maximum in accounts-service yet; add one before enabling them.
- **Accounts-ids migration guard** — `20261205120000_AccountsServiceIds` refuses to run (SQL error 50020) while `Wagers` or `LineShades` hold rows with the old betting-service ids. On Development startup (the only place the service migrates itself), `Data/AccountsIdsMigrationGuard.cs` deletes those test rows first, with a warning. Rolling the migration back refuses too (50021) while rows exist. Dev and E2E databases are simply reseeded (`scripts/e2e/seed.mjs`).
- **No copies of customers or agents** (phase 3). Migration `20261205150000_DropAccountsCopies` drops `Agents`, `AgentPermissions`, `Customers`, `CustomerBalances`, `CustomerLimits` and the old `Transactions` table, and `/api/internal/*` provisioning is gone. The migration refuses (SQL error 50022) if the old `Transactions` table still has rows, since those were money movements.
- **Entities** live in `src/Entities` (`BettingService.Entities`): games, periods, lines, shades, sport types, wagers and audit. Only `Cog.Domain.Common` (result and paging types) comes from `shared/domain`.
- **Payout calculations** — standard -110 juice (risk $110, win $100), parlay multipliers, and teaser point adjustments are computed in `Services/PayoutCalculatorService.cs`, ported from the Delphi `BetMaker` business logic.
- **Real-time odds** — the `betting-ui` receives live odds updates via the `alerts-service` SignalR hub; `betting-service` publishes line change events to Redis.
- **Audit log** — every wager creation and cancellation is written to `AuditLogs` with before/after JSON snapshots.
- **Startup migrations (Development only)** — `Data/StartupMigrator.cs`. A model change without a migration, a migration guard refusing (5002x) or any other migration failure stops startup, rather than leaving the API running on a half-migrated schema. Only an unreachable SQL Server is logged and skipped, so the API can start without it. Deployed environments do not migrate at startup.
- **EF Core migrations** — run `dotnet ef migrations add <Name>` from `src/` to create new migrations. The model (`Data/Configurations`) and the snapshot describe exactly the schema the migrations build: `MigrationSnapshotTests` fails on any difference, and `PendingModelChangesWarning` is no longer ignored. The two finding #20 migrations were hand-written while the model still lacked configuration for most tables; that drift is fixed and the snapshot is EF-generated again.
