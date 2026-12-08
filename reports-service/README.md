# reports-service

Reporting API for the COG platform. Provides wager activity, transaction, and agent performance reports. Replaces the `WebReports` ASP.NET WebForms application.

**Port:** `5070` (http) / `5071` (https)  
**Database:** `COGDB` (SQL Server, read-only reporting queries)

---

## API Endpoints

Every route needs a token with `Reports.View` or `Reports.Export`, and is then limited by `ReportAccessService`:
- Admin, services and staff with those permissions see everything.
- Agents and master agents see their own hierarchy, and only their own login's wager activity.
- Customers see nothing.

### Reports

| Method | Route | Description |
|---|---|---|
| `GET` | `/api/reports/wagers?loginId=&from=&to=` | Ticket-writer activity (`rptBetMakerActivity`). `loginId` (at most 20 characters), `from` and `to` are required; `to` is inclusive. |
| `GET` | `/api/reports/transactions?agentId=&customerId=&from=&to=&includeAgentTransactions=` | Changed customer transactions for an agent's hierarchy, or one customer when `customerId` is given. Dates default to the last 7 days. |
| `GET` | `/api/reports/agents?agentId=&search=` | Agent search (`ICBBSearchAgent`); `search` at most 10 characters. |
| `GET` | `/api/reports/customers?agentId=&search=` | Customer search with balance (`ICBBSearchCust`); `search` at most 10 characters. |
| `GET` | `/api/reports/packages?viewDepartment=&from=&to=&agentDestination=` | Package tracker (`rptPackageTracker`); full report access only. Dates default to the last 7 days. |

Results are plain JSON arrays (not paginated).

Inputs the legacy procedures cannot take are refused with a 400 and the reason:
- a `loginId` or `search` longer than the procedure's parameter (it used to be cut silently);
- a date outside SQL Server `datetime` (1753-01-01 to 9999-12-30);
- `from` after `to`.

Missing or invalid wager dates used to reach SqlClient and fail with a 500.

### Health

| Method | Route | Description |
|---|---|---|
| `GET` | `/health/live` | Liveness probe (process only) |
| `GET` | `/health/ready` | Readiness probe: the legacy database answers `SELECT 1` (503 otherwise) |

---

### Who can see what

All endpoints need the `Reports.View` or `Reports.Export` permission. On top of that
(`ReportAccessService`):

| Caller | wagers | transactions / agents / customers | packages |
|---|---|---|---|
| Admin, internal service, staff (Employee login) holding `Reports.View` or `Reports.Export`: ReportsViewer, Supervisor, SuperAdmin, ReadOnly, LinesManager | any login | any agent or customer | yes |
| Master agent, agent | own login only | own agent and its sub-agents (`fn_GetSubAgentHierarchyByID`), and their customers | 403 |
| Anyone else (customers; staff without a report permission: TicketWriter, Cashier, AgentManager, LinesMaker; sub-agents) | 403 | 403 | 403 |

Staff are authorized by the permissions auth-service gives their role, not by role name, so
editing a role's permissions in admin-ui changes what it can read. An Employee login that also
holds an agent or customer role is not staff and gets no global access.

This assumes an agent token's `domain_id` is the legacy COGDB `idAgent`. Every query has a
120-second command timeout.

## Configuration

`src/appsettings.json`:
```json
{
  "ConnectionStrings": {
    "DefaultConnection": "Server=localhost;Database=COGDB;..."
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
dotnet run --launch-profile http
# Listening on http://localhost:5070
# No migrations — reporting service uses read-only cross-service queries
```

### Ports

| Profile | URL |
|---|---|
| `http` | `http://localhost:5070` |
| `https` | `https://localhost:5071` |

### Swagger UI

Open `http://localhost:5070/swagger`.

To test protected endpoints:
1. Get a token from auth-service: `POST http://localhost:5010/api/auth/login` with `{ "loginName": "admin", "password": "Admin123!" }`
2. Copy **only** the `accessToken` value (the `eyJ...` string — do not include `refreshToken` or surrounding JSON)
3. Click **Authorize** in Swagger and paste just the token (no `Bearer ` prefix)

---

## Testing

95 tests. Run from `modernization/`:

```bash
# Unit tests only (no Docker)
dotnet test reports-service/ReportsService.sln --filter "FullyQualifiedName!~Integration"
# Everything: Testcontainers starts SQL Server 2022 with a small stand-in for the legacy tables, function and procedures
dotnet test reports-service/ReportsService.sln
```

**Coverage gate.** CI fails below 90% line or branch coverage (see `coverage.runsettings`). To check locally:

```bash
dotnet test reports-service/ReportsService.sln --settings coverage.runsettings --collect:"XPlat Code Coverage" --results-directory coverage
python3 scripts/check-coverage.py "coverage/**/coverage.cobertura.xml"
```

What the suites cover, beyond the happy paths:
- **Access:**
  - every report by Admin, service, reviewing staff, agents, master agents, customers, and Employee logins holding an agent role;
  - an agent's own login only, case-insensitively;
  - hierarchy look-ups skipped when not needed.
- **Legacy data:** NULL columns in every report come back as empty strings, zero or inactive.
- **Input limits:**
  - over-long `loginId` and `search`;
  - missing wager dates;
  - dates outside SQL Server's range;
  - `from` after `to`, including a lone early `to` against the 7-day default.
- **Readiness:**
  - healthy with the database;
  - 503 without it, with no connection details in the response;
  - liveness unaffected.
- **Hosting:** Swagger in Development only; CORS allows only configured origins (none by default).

---

## Docker

```bash
docker build -f reports-service/Dockerfile -t cog/reports-service:local .

docker run -p 5070:8080 \
  -e ConnectionStrings__DefaultConnection="..." \
  -e Jwt__SecretKey="..." \
  cog/reports-service:local
```

---

## Known Issues

| Issue | Cause | Fix |
|---|---|---|
| `IDX10517 The signature key was not found` | .NET 10 JWT bearer defaults to `JsonWebTokenHandler`, which rejects tokens without a `kid` header | Fixed — `UseSecurityTokenValidators = true` in `AddJwtBearer` forces legacy `JwtSecurityTokenHandler` |
| `Cannot generate SSPI context` | `Trusted_Connection=True` fails on localhost SQL Server | Use SQL auth in `appsettings.Development.json`: `User ID=sa;Password=...` |

---

## Architecture Notes

- **Read-only** — `reports-service` has no EF Core `DbContext` migrations. It runs raw SQL queries against the shared COGDB read replica (or the primary in dev). This mirrors the legacy approach where WebReports used `DataSet`-based ADO.NET queries.
- **No write operations** — the service has no `POST`/`PUT`/`DELETE` endpoints. It is a pure reporting read path and can safely connect to an RDS read replica.
- **Parameterized queries** — all SQL is parameterized (`SqlParameter`) to prevent SQL injection. No string concatenation for user-supplied filter values.
- **Pagination** — all report endpoints use `OFFSET / FETCH NEXT` SQL pagination and return `{ items, page, pageSize, totalCount }`.
