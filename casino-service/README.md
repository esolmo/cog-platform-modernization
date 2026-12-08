# casino-service

Live Dealer casino wallet for the COG platform. It registers customers as players with the external Live Dealer vendor, opens lobby sessions, and moves money between the customer's COG account and the vendor's chips. Replaces the Classic ASP pages in `Cog-web-betting/crazyhorse/`.

**Port:** `5080`  
**Database:** `COGDB_Casino` (SQL Server): `CasinoPlayers` and `CasinoTransactions`  
**Depends on:** accounts-service (balance and ledger, with a service token) and the vendor's XML API (`Casino:ApiBaseUrl`)

---

## API

Every route needs a customer login: the customer is the token's `domain_id`, and an agent, staff or service token gets 403.

| Method | Route | Description |
|---|---|---|
| `POST` | `/api/casino/register` | Register the caller with the vendor: `{ "nickname": "..." }` (required, at most 50 characters). The vendor may adjust the nickname; the stored one is the vendor's |
| `GET` | `/api/casino/session` | Log in at the vendor: lobby URL (with the session ticket), casino balance, bonus balance and playthrough |
| `GET` | `/api/casino/balance` | The COG available balance and the casino balances |
| `POST` | `/api/casino/deposit` | Buy chips: `{ "amount": 25.00 }` (more than 0, at most 2 decimals) |
| `POST` | `/api/casino/withdraw` | Sell chips back to the COG account, same body |

Refusals return `{ error, code }`:

| Status | Code | Meaning |
|---|---|---|
| 400 | `ALREADY_REGISTERED` | The customer is already a player (also when two registrations race) |
| 400 | a vendor code, `VENDOR_ERROR` or `NO_RESPONSE` | The vendor refused, or gave no usable answer, before any money moved |
| 404 | `NOT_REGISTERED` | Register first |
| 422 | `INSUFFICIENT_FUNDS`, `LEDGER_REJECTED` | accounts-service refused the debit |
| 503 | `ACCOUNTS_UNAVAILABLE` | accounts-service could not be reached; nothing moved, retry |
| 202 | `TRANSFER_PENDING`, `SETTLEMENT_PENDING` | The transfer is in flight and will be finished by reconciliation: do not retry |

## How money moves

- **Deposit:** the customer is debited in accounts-service first (credit-checked), then the chips are bought at the vendor (init, then confirm). If the vendor refuses, the debit is reversed with a compensating credit.
- **Withdrawal:** the chips are sold at the vendor first, then the customer is credited.
- Each transfer is a `CasinoTransaction` row. Its id is the vendor document number, and the ledger references are `casino:deposit:{id}`, `casino:deposit:{id}:refund` and `casino:withdrawal:{id}`. accounts-service applies a reference once, so a re-sent step never moves money twice.
- **Once recorded, a transfer runs to the end** even if the caller disconnects. The vendor client gives up after 30 seconds.
- **An unknown outcome is never reversed blindly.** The vendor's init only prepares a transfer, so a refusal or no answer there is safe to undo. But if the confirm step gets no answer, the chips may or may not have moved. A refund then could pay the customer twice, and calling the sale off could lose their money. Such a transfer stays `Pending` with the vendor's references, the caller gets 202 `TRANSFER_PENDING`, and the service logs an error starting with `RECONCILE:`. A withdrawal whose account credit fails after the sale, and a deposit whose refund fails, are treated the same way (`SETTLEMENT_PENDING` / `RECONCILE:`).
- Amounts go to and from the vendor in the invariant culture (`1234.50`), whatever the server's culture. The vendor's answers, which can hold a session ticket, are never logged; at Debug level only their root element and length are. An answer that declares a DTD is refused (no entity expansion) and counts as no answer.

## Configuration

| Key | Default | |
|---|---|---|
| `ConnectionStrings:DefaultConnection` | | SQL Server |
| `Casino:ApiBaseUrl` | `https://ittds.newland.cr/api/connect.php` | The vendor's XML API |
| `Casino:LobbyBaseUrl` | `https://ittds.newland.cr/entrance/playervalid.php` | `?ticket=` is appended (escaped) |
| `Casino:CustomerSource` / `Casino:DefaultCountryCode` | `itds` / `US` | Sent on registration |
| `Casino:CasinoId` | `2` | This casino's id; a customer can be a player at each casino once |
| `Services:AccountsService:BaseUrl` | | accounts-service |
| `Jwt:*` | | Token validation (see `shared/service-defaults`) |

> The development configuration points at the **real vendor**. Don't run deposits or withdrawals locally without a sanctioned test account.

## Running

```bash
cd casino-service/src
dotnet run          # http://localhost:5080, Swagger at /swagger in Development
```

In Development the service applies its EF migrations at start-up. A failed migration is logged and the service still starts. Elsewhere, run the scripts in [database/migrations/casino-service](../database/migrations/casino-service/) in order with `sqlcmd -b -I` (see [database/README.md](../database/README.md)). Each is the idempotent script EF generates for one migration and records itself in `__EFMigrationsHistory`, so the service treats it as applied. A new migration needs its script: `dotnet ef migrations script <previous> <new> --idempotent`, saved as the next `NNN_<Name>.sql`; a test fails until it is there and matches.

- Migration `20261208041848_FilterUnnumberedDocumentNumber` makes the unique index on `DocumentNumber` ignore 0. A transfer is first saved with 0 and numbered in a second save, so before this two transfers starting together collided on the index. The migration also drops a leftover database default on `CasinoPlayers.CasinoId`; the service always writes the value.

Health: `/health/live` (the process is up) and `/health/ready` (the database answers; 503 otherwise).

## Testing

```bash
dotnet test CasinoService.sln --settings ../coverage.runsettings --collect:"XPlat Code Coverage"
```

121 tests (94 unit, 27 integration). The integration tests need Docker: they start SQL Server with Testcontainers and replace the vendor and accounts-service with in-memory stubs.

- **Unit:** the service's registration, session, balance and both transfer flows, including refusals at each step, no answer from the vendor's init or confirm, failed refunds and credits, a caller that disconnects mid-transfer, and a registration race. Also the controller's access rule and status codes, the request validators, and the XML client: escaping, invariant amounts, missing elements, a DTD in the answer, failures without details, every kind of no answer, cancellation, and the ticket never reaching the log.
- **Integration:** the HTTP API end to end on SQL Server. Also how the host starts (Swagger in Development only, a failed start-up migration, readiness following the database), that the migrated schema matches the model, that transfers starting together do not collide on the document number, and that the SQL scripts match the migrations one for one and build a database the service accepts (run twice, they change nothing).

CI (`build-test-casino`) fails below 90% line or branch coverage.
