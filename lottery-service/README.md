# lottery-service

Pick3 and Pick4 lottery ticket service for the COG platform. Handles drawing management, ticket purchase, combinatorial pick expansion (boxed picks), drawing results and ticket grading. Replaces the `Lottery` ASP.NET WebForms application and its LINQ-to-SQL data layer.

**Port:** `5060` (http) / `5061` (https)  
**Database:** `COGDB_Lottery` (SQL Server)

---

## API Endpoints

### Games

| Method | Route | Auth | Description |
|---|---|---|---|
| `GET` | `/api/lottery/games` | Bearer | List available lottery games (Pick3, Pick4) |
| `GET` | `/api/lottery/games/{id}` | Bearer | Get one game |

### Drawings

| Method | Route | Auth | Description |
|---|---|---|---|
| `GET` | `/api/lottery/games/{id}/drawings` | Bearer | The game's drawings that can be bought now: active, before the sales cutoff, at most 7 days ahead |

Drawings are created by the database seed (`database/seed/04_lottery_games.sql`); the API has no endpoint to create them.

### Results and grading

| Method | Route | Auth | Description |
|---|---|---|---|
| `GET` | `/api/lottery/drawings/results?days=7` | Admin, LotteryManager, staff with Lottery.Manage, service | Drawings held in the last 1-31 days (default 7, at most 200), newest first, with their result, who posted it, and ticket / pending-ticket counts (lottery-ui's results screen) |
| `PUT` | `/api/lottery/drawings/{id}/result` | Admin, LotteryManager, staff with Lottery.Manage, service | Post the drawn digits (`{ "winningNumbers": "123" }`, four digits for Pick 4) and grade the drawing's tickets |
| `PUT` | `/api/lottery/drawings/{id}/result/correction` | Admin, service | Correct a posted result: `{ "winningNumbers": "456", "reason": "..." }` (reason required, at most 500 characters). Re-grades every ticket of the drawing |
| `POST` | `/api/lottery/drawings/{id}/grade` | Admin, LotteryManager, staff with Lottery.Manage, service | Grade the drawing's pending tickets again (retries winners whose payout was not accepted) |

Both return a summary: `ticketsGraded`, `winners`, `totalPaid`, `ticketsAwaitingPayout`. Refusals return `{ error, code }`: 403; 404 `NOT_FOUND`; 400 `INVALID_REQUEST` (not the game's digit count, or not 0-9); 422 `DRAWING_NOT_HELD` (before the drawing time), `RESULT_NOT_POSTED` (grade without a result); 409 `RESULT_ALREADY_POSTED`.

- **A posted result changes only by an Admin correction.** Posting the same digits again only re-runs grading; other digits are refused (409 `RESULT_ALREADY_POSTED`). The drawing records who posted it and when.
- **Corrections.** A correction records the previous and new digits, the reason, who made it and when (`DrawingResultCorrections`, listed by the results endpoint), and gives the drawing a new `ResultVersion`. Every ticket graded under an older version is re-graded: the difference between its new and its old payout is credited, or debited (winnings taken back), with the reference `lottery:ticket:{id}:correction:v{version}`, and the ticket changes only once the ledger accepted it. A difference the ledger refuses (e.g. the customer no longer has the credit to give winnings back) leaves the ticket with its earlier grading, counted in `ticketsAwaitingAdjustment`; grading again retries it. Two corrections at once: the second gets 409 `CONFLICT`. The summary adds `resultVersion`, `ticketsRegraded`, `netAdjustment` and `ticketsAwaitingAdjustment`.
  - *Edge case:* a winner whose first payout's outcome was unknown (accounts-service unreachable) and whose payout a correction changes gets a different amount under the same `:payout` reference; the ledger refuses that as `REFERENCE_CONFLICT` and the ticket stays pending for someone to check the ledger by hand.
- **A pick wins when its numbers equal the drawn digits in order.** Boxed picks were stored as one straight entry per permutation at purchase, so the same rule grades them. A ticket's payout is the sum of its winning entries' `Prize`, to the cent.
- **Payouts go through accounts-service's ledger** (`CreditAsync`, type `WagerSettlement`) with the reference `lottery:ticket:{id}:payout`. A ticket is marked `Won` only after the credit is accepted; one that is not accepted stays `Pending` and is counted in `ticketsAwaitingPayout`. Grading again retries it, and the ledger applies a reference once, so a retry or two graders at once never pay twice.
- **Large drawings finish in the background.** A request grades at most `LotteryGrading:MaxTicketsPerRequest` tickets (default 2000) and reports the rest as `ticketsRemaining`. `LotteryGradingWorker` (a hosted service) grades, every `LotteryGrading:WorkerIntervalSeconds` (default 60; 0 turns it off), up to `WorkerDrawingsPerRound` (default 50) drawings that have a result and tickets still to grade or re-grade: those left by the limit, payouts or adjustments the ledger refused, or a crash. Rounds walk the drawings by id and wrap around, so drawings that stay stuck cannot hold back the others. With several replicas each runs a worker; the ledger references keep any overlap from moving money twice (it only repeats work).
- Ticket responses carry `status` (`Pending`, `Won`, `Lost`), `payout` (0 when lost, null while pending), `gradedAt`, the drawing's `winningNumbers` and the game's `gameType`.
- Migration `20261206234942_AddTicketGrading` (or `database/migrations/lottery-service/003_AddTicketGrading.sql`) adds the columns; its rollback refuses (50041) once a result is posted or a ticket graded.
- **Prizes are set per game.** Each game has a straight and a boxed prize multiplier (prize per unit staked; a boxed pick's stake is split over its permutations, each paying the boxed multiplier times its share). Both start at 100, the value that was hard-coded. Admin, LotteryManager and staff with Lottery.Manage read them with `GET /api/lottery/games/prizes` and set them with `PUT /api/lottery/games/{id}/prizes` (`{ "straightPrizeMultiplier": 600, "boxedPrizeMultiplier": 100 }`, each 1-10000 with at most 2 decimals; the change and who made it are logged and stored on the game). `GET /api/lottery/games` shows customers both multipliers. A ticket's prize is fixed at purchase: changing the multipliers only affects tickets bought afterwards. The legacy system also allowed per-customer prizes (Parameters table); that is not carried over.
- Migration `20261207004042_AddGamePrizes` (or `005_AddGamePrizes.sql`) adds the multipliers (default 100) and who changed them; its rollback refuses (50043) once a game's prizes have been changed.
- Migration `20261207002627_AddResultCorrections` (or `004_AddResultCorrections.sql`) adds `ResultVersion`, `GradedVersion` and the correction history (existing results become version 1); its rollback refuses (50042) once a result has been corrected.

### Tickets

| Method | Route | Auth | Description |
|---|---|---|---|
| `POST` | `/api/lottery/tickets` | Bearer (customer) | Purchase a ticket |
| `POST` | `/api/lottery/tickets/preview` | Bearer | Expand picks (boxed permutations, cost) without buying |
| `GET` | `/api/lottery/tickets/my` | Bearer (customer) | The caller's tickets |
| `GET` | `/api/lottery/tickets/{id}` | Bearer | Ticket detail (customers see only their own) |

A refused purchase returns `{ error, code }`: 404 `DRAWING_NOT_FOUND`; 422 `DRAWING_EXPIRED`, `SALES_CLOSED`, `PLAY_DATE_MISMATCH`, `DATE_OUT_OF_RANGE`, `INSUFFICIENT_BALANCE`, `LEDGER_REJECTED`; 503 `ACCOUNTS_UNAVAILABLE`; 400 `INVALID_REQUEST` (including a Pick 3 pick with a non-zero `Number4`).

The preview uses the request's drawing to know the game, so it returns 404 `DRAWING_NOT_FOUND` for an unknown drawing.

### Health

| Method | Route | Description |
|---|---|---|
| `GET` | `/health/live` | Liveness probe |
| `GET` | `/health/ready` | Readiness probe |

---

## Pick Types

| Code | Name | Description |
|---|---|---|
| `1` | Straight | Exact match required. 1 entry per pick |
| `2` | Boxed | Any order wins. Expands to all permutations |

### Boxed pick expansion

| Game | Numbers | Permutations | Amount split |
|---|---|---|---|
| Pick3 | 3 unique digits | 3! = 6 | `amount / 6` per entry |
| Pick4 | 4 unique digits | 4! = 24 | `amount / 24` per entry |

The game decides how many numbers a pick has: a Pick 4 pick ending in 0 has four. Repeated digits give fewer, distinct permutations (1-1-2 boxed: 3). The ticket total is the sum of the amounts entered, to the cent: a $1 box is charged $1.00, though its six entries are $0.1666… each.

The expansion is handled by the `Permutations<T>` class (ported from `Facet.Combinatorics`) in `src/Combinatorics/`.

---

## Configuration

`src/appsettings.json`:
```json
{
  "ConnectionStrings": {
    "DefaultConnection": "Server=localhost;Database=COGDB_Lottery;..."
  },
  "Jwt": {
    "SecretKey": "CHANGE_ME_IN_PRODUCTION_USE_A_LONG_RANDOM_SECRET",
    "Issuer": "cog-auth-service",
    "Audience": "cog-services"
  }
}
```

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
cd src
dotnet ef database update
# Seeds Pick3 (Id=1) and Pick4 (Id=2) game records automatically

dotnet run --launch-profile http
# Listening on http://localhost:5060
```

### Database schema

Outside development, run the scripts in [database/migrations/lottery-service](../database/migrations/lottery-service/) in order with `sqlcmd -b -I` against `CogLottery` (see [database/README.md](../database/README.md)).

- Each script is the idempotent script EF generates for one migration. It records itself in `__EFMigrationsHistory`, so the service treats it as applied. The Pick 3 and Pick 4 games come with `001`; `seed/04_lottery_games.sql` then finds them present and adds only drawings.
- A new migration needs its script: `dotnet ef migrations script <previous> <new> --idempotent`, saved as the next `NNN_<Name>.sql`. A test fails until the script is there and matches.
- The previous hand-written scripts wrote no EF history and differed from the migrations: `DateToPlay` was `date`, `Description` was limited to 500 characters, there were other indexes and defaults, and no games. A database built from them has to be built again from these scripts. In Development the service still adopts one at `InitialCreate` and migrates it forward, but `DateToPlay`, the indexes and the defaults stay as the old script made them.
- The model has no changes outside the migrations, so start-up no longer ignores EF's `PendingModelChangesWarning`; a model change without its migration makes the script test fail.

### Ports

| Profile | URL |
|---|---|
| `http` | `http://localhost:5060` |
| `https` | `https://localhost:5061` |

### Swagger UI

Open `http://localhost:5060/swagger`.

To test protected endpoints:
1. Get a token from auth-service: `POST http://localhost:5010/api/auth/login` with `{ "loginName": "admin", "password": "Admin123!" }`
2. Copy **only** the `accessToken` value (the `eyJ...` string — do not include `refreshToken` or surrounding JSON)
3. Click **Authorize** in Swagger and paste just the token (no `Bearer ` prefix)

---

## Testing

166 tests. Run from `modernization/`:

```bash
# Unit tests only (no Docker)
dotnet test lottery-service/LotteryService.sln --filter "FullyQualifiedName!~Integration"
# Everything, including integration tests (Testcontainers starts SQL Server 2022)
dotnet test lottery-service/LotteryService.sln
```

**Coverage gate.** CI fails below 90% line or branch coverage. The numbers leave out the shared
libraries, EF migrations and generated code (see `coverage.runsettings`). To check locally:

```bash
dotnet test lottery-service/LotteryService.sln --settings coverage.runsettings --collect:"XPlat Code Coverage" --results-directory coverage
python3 scripts/check-coverage.py "coverage/**/coverage.cobertura.xml"
```

What the suites cover, beyond the happy paths:
- **Purchases:**
  - every malformed request (drawing id, pick type, missing, empty or `null` picks, 51 picks, amounts at 0, over 1,000 or with 3 decimals, digits outside 0-9) is refused before anything is charged, and the limits themselves are accepted;
  - each ledger refusal maps to its status;
  - when the ticket cannot be stored, the debit is refunded under the purchase's reference and the error surfaces;
  - sales cut-off, play date and advance-purchase limits.
- **Ticket queries:**
  - a customer sees only their own tickets; other non-staff logins see none;
  - `from`/`to` bounds are compared in UTC, also when sent with an offset.
- **Boxed picks:**
  - repeated digits give only distinct orders (1-2-1 → 3, 7-7-7-7 → 1);
  - the enumerator's reset and bounds;
  - prime factoring beyond the small-prime table.
- **Grading:**
  - results, corrections and re-grades;
  - the background worker's timer loop, shutdown, and failed rounds.
- **Hosting:**
  - Swagger in Development only;
  - a database built by the T-SQL scripts (InitialCreate's tables, no EF history) is adopted at InitialCreate and migrated forward;
  - a failed start-up migration does not stop the service;
  - CORS allows only configured origins (none by default).
- **SQL scripts:** one per migration, each matching what EF generates for it; running them twice on a new database, or the full idempotent script EF generates, leaves nothing to migrate (`SqlScriptsTests`).

---

## Docker

```bash
docker build -f lottery-service/Dockerfile -t cog/lottery-service:local .

docker run -p 5060:8080 \
  -e ConnectionStrings__DefaultConnection="..." \
  -e Jwt__SecretKey="..." \
  cog/lottery-service:local
```

---

## Known Issues

| Issue | Cause | Fix |
|---|---|---|
| `IDX10517 The signature key was not found` | .NET 10 JWT bearer defaults to `JsonWebTokenHandler`, which rejects tokens without a `kid` header | Fixed — `UseSecurityTokenValidators = true` in `AddJwtBearer` forces legacy `JwtSecurityTokenHandler` |
| `Cannot generate SSPI context` | `Trusted_Connection=True` fails on localhost SQL Server | Use SQL auth in `appsettings.Development.json`: `User ID=sa;Password=...` |

---

## Architecture Notes

- **Combinatorics** — `src/Combinatorics/Permutations.cs` is a self-contained port of `Facet.Combinatorics`. It generates all permutations lazily without materialising the full list upfront.
- **Closed drawing guard** — `POST /api/lottery/tickets` checks `Drawing.IsOpen` and `Drawing.CutoffTime` before inserting. Returns HTTP 422 with a problem detail if the drawing is not accepting tickets.
- **Balance check** — ticket purchase calls `accounts-service` to verify the customer has sufficient available credit before inserting the ticket.
- **Play date must match the drawing** — each drawing is one dated draw (UTC). `DateToPlay` must be that draw's UTC date (a time of day is ignored; a value with an offset is converted to UTC first), otherwise the purchase is refused with HTTP 422 and code `PLAY_DATE_MISMATCH`, before any money is taken. The ticket's `DateToPlay` and `EventDate` are the drawing's own date and time.
  - *Why UTC and not the drawing's `TimeZoneId`:* the drawings list, lottery-ui ("Play Date (UTC)") and this check all use the UTC day. The seeded draws (11:00, 16:30 and 22:00 UTC) fall on the same day in UTC and in `America/New_York`. A draw after 00:00 UTC (8 pm New York time) would have a different UTC day than its local day; adding one means comparing in the drawing's own zone, on the server and in the UI together.
  - Tickets sold before this rule may name another day; `database/repair/2026-12_lottery-ticket-play-date-audit.sql` lists and corrects them.
- **Number4 default** — `LotteryPickEntries.Number4` defaults to `0` for Pick3 entries to keep a single table structure for both game types.
