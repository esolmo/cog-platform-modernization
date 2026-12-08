# alerts-service

Real-time alert notification service for the COG platform. Broadcasts betting alerts to connected agents via SignalR, with Redis as the pub/sub backplane for horizontal scaling. Replaces the Node.js `InstantAction` service (Socket.IO + Redis).

**Port:** `5040` (http) / `5041` (https)  
**Database:** `COGDB_Alerts` (SQL Server)  
**PubSub:** Redis (SignalR backplane only)

---

## API Endpoints

All routes need a bearer token. An agent login (user_type `Agent`) may use only its own agent id (`domain_id`); Admin and internal services may use any. Other logins are refused.

### Alerts

| Method | Route | Who | Description |
|---|---|---|---|
| `GET` | `/api/alerts?agentId=N` | agent, Admin, service | The agent's unexpired alerts, newest first, at most 200 (legacy `/gd`). See the query parameters below. |
| `POST` | `/api/alerts` | Admin, service | Create an alert. It is a VIP alert when the customer is on the agent's VIP list. |
| `DELETE` | `/api/alerts/{id}` | agent, Admin, service | Dismiss an alert. Another agent's alert answers 404, the same as a missing one. |
| `POST` | `/api/alerts/broadcast` | Admin, service | Push an alert to the owning agent's group and to admins (legacy `/ac`). |
| `POST` | `/api/alerts/unalert/{customerId}?agentId=N` | Admin, service | Tell the agent's group to drop the customer's alert (legacy `/un`). `agentId` is required. |

`GET /api/alerts` query parameters (legacy names):

| Parameter | Meaning |
|---|---|
| `lastWagerNumber` | Only wagers after this one. |
| `typesFilter` | Alert types to show, e.g. `1,2,13`. Empty, or no valid code, shows every type. |
| `sportsFilter` | Sports to **hide**, each `sporttype_subsporttype_period`, e.g. `NFL_GAME_1H,NBA_GAME_GAME`. A ticket with any leg in one of them is hidden. |
| `showSharp`, `showSquare` | `false` hides sharp or square action. |
| `filterAmount` | Minimum wager amount. |
| `sendVipEmail` | `true` emails each VIP alert to the agent's configured address, **once per alert**, however often it is polled. The address cannot be passed in. |

### VIP settings and customers

| Method | Route | Who | Description |
|---|---|---|---|
| `GET` | `/api/alerts/vip/{agentId}` | agent, Admin, service | VIP customers (by login) and the notification email (legacy `/gcvip`). |
| `PUT` | `/api/alerts/vip` | agent, Admin, service | Replace the VIP list and email (legacy `/upvip`). Up to 500 customers. A blank or null email turns VIP emails off; otherwise it must be one plain address. |
| `GET` | `/api/alerts/customers/{agentId}` | agent, Admin, service | The agent's VIP customers (legacy `/gc`). |
| `GET` | `/api/alerts/email/{agentId}` | agent, Admin, service | The notification email (legacy `/getEmail`). |

Invalid requests get a 400 problem response naming the field: lengths match the database columns, wager and alert types must be known codes, and an alert's `ExpiresAt` must be in the future (a time with no offset is taken as UTC).

### Health

| Method | Route | Description |
|---|---|---|
| `GET` | `/health/live` | Liveness probe (process only) |
| `GET` | `/health/ready` | Readiness probe (checks the database) |

---

## SignalR Hub

**Hub URL:** `/hubs/alerts`

An agent login joins its own group (`agent:{id}`); Admin joins `admins`. Other logins connect but receive nothing. Groups are assigned from the token, so a client cannot subscribe to another agent.

### Server → Client events

| Event | Payload | Description |
|---|---|---|
| `connected` | login name | Sent once when the connection opens (legacy `au`). |
| `alert` | `AlertTicketDto` | New alert for this agent. |
| `unAlert` | customer id | Drop this customer's alert. |

### Client → Server

| Method | Description |
|---|---|
| `Echo` | Keep-alive; no response. |

### JavaScript / TypeScript client example
```typescript
import * as signalR from '@microsoft/signalr'

const connection = new signalR.HubConnectionBuilder()
  .withUrl('/hubs/alerts', {
    accessTokenFactory: () => localStorage.getItem('accessToken') ?? ''
  })
  .withAutomaticReconnect()
  .build()

connection.on('alert', (alert) => {
  console.log('New alert', alert)
})

await connection.start()
```

---

## Configuration

`src/appsettings.json`:
```json
{
  "ConnectionStrings": {
    "DefaultConnection": "Server=localhost;Database=COGDB;...",
    "Redis": "localhost:6379"
  },
  "Jwt": {
    "SecretKey": "CHANGE_ME_IN_PRODUCTION_USE_A_LONG_RANDOM_SECRET",
    "Issuer": "cog-auth-service",
    "Audience": "cog-services"
  },
  "Email": {
    "From": "alerts@cog.local",
    "Host": "smtp.example.com",
    "Port": "587",
    "Username": "",
    "Password": ""
  },
  "AlertPurge": {
    "IntervalMinutes": 60,
    "RetentionHours": 24,
    "BatchSize": 1000
  },
  "AllowedOrigins": [
    "http://localhost:5173",
    "http://localhost:5174"
  ]
}
```

| Variable | Description |
|---|---|
| `ConnectionStrings__DefaultConnection` | SQL Server connection string |
| `ConnectionStrings__Redis` | Redis connection string (also used as SignalR backplane) |
| `Jwt__SecretKey` | Same key as auth-service (token validation only) |
| `Email__Host` / `Email__Password` | SMTP for email alert delivery (store password in AWS Secrets Manager) |
| `AllowedOrigins` | CORS whitelist for SignalR WebSocket upgrade |
| `AlertPurge__IntervalMinutes` | Minutes between purges of expired alerts (default 60; 0 turns the purge off) |
| `AlertPurge__RetentionHours` | How long an expired alert is kept before it is deleted (default 24) |
| `AlertPurge__BatchSize` | Alerts deleted per statement (default 1000) |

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
# Requires Redis running
docker run -d -p 6379:6379 redis:7-alpine

cd src
dotnet ef database update
dotnet run --launch-profile http
# Listening on http://localhost:5040
```

### Ports

| Profile | URL |
|---|---|
| `http` | `http://localhost:5040` |
| `https` | `https://localhost:5041` |

### Swagger UI

Open `http://localhost:5040/swagger`.

To test protected endpoints:
1. Get a token from auth-service: `POST http://localhost:5010/api/auth/login` with `{ "loginName": "admin", "password": "Admin123!" }`
2. Copy **only** the `accessToken` value (the `eyJ...` string — do not include `refreshToken` or surrounding JSON)
3. Click **Authorize** in Swagger and paste just the token (no `Bearer ` prefix)

### Database schema

In Development the service applies its EF migrations at start-up. A failed migration is logged and the service still starts. Elsewhere, run the scripts in [database/migrations/alerts-service](../database/migrations/alerts-service/) in order with `sqlcmd -b -I` (see [database/README.md](../database/README.md)).

- Each script is the idempotent script EF generates for one migration. It records itself in `__EFMigrationsHistory`, so the service treats it as applied.
- A new migration needs its script: `dotnet ef migrations script <previous> <new> --idempotent`, saved as the next `NNN_<Name>.sql`. A test fails until the script is there and matches.
- The previous hand-written `001_InitialCreate.sql` built a different schema (`CreatedAt` instead of `InsertedAt`, no `AgentVipCustomers`, no EF history), which the service could not use. A database built from it has to be dropped and rebuilt from these scripts. Alerts are short-lived (purged a day after they expire), so that loses only the VIP settings, which agents re-enter.
- The model has no changes outside the migrations, so the service no longer suppresses EF's pending-model-changes warning. A model change without its migration now makes the start-up migration refuse (logged), and the script test fails.

---

## Testing

145 tests. Run from `modernization/`:

```bash
# Unit tests only (no Docker)
dotnet test alerts-service/AlertsService.sln --filter "FullyQualifiedName!~Integration"
# Everything, including integration tests (Testcontainers starts SQL Server 2022 and Redis 7)
dotnet test alerts-service/AlertsService.sln
```

**Coverage gate.** CI fails below 90% line or branch coverage. The numbers leave out the shared
libraries, EF migrations and generated code (see `coverage.runsettings`). To check locally:

```bash
dotnet test alerts-service/AlertsService.sln --settings coverage.runsettings --collect:"XPlat Code Coverage" --results-directory coverage
python3 scripts/check-coverage.py "coverage/**/coverage.cobertura.xml"
```

What the suites cover, beyond the happy paths:
- **Access:** an agent is refused every other agent's alerts, VIP settings, customers and email, and another agent's alert looks missing on dismiss. A staff login that is not Admin is refused.
- **Filters:**
  - type codes, including all-invalid lists;
  - sports exclusion in legacy key form, case-insensitive, any leg;
  - sharp and square action;
  - newest first, capped at 200.
- **VIP alerts:**
  - marked from the agent's VIP list on creation;
  - emailed once however often or concurrently polled (`ClaimingAVipEmail_SucceedsForExactlyOneOfManyConcurrentCallers`);
  - never to a caller-supplied address.
- **VIP settings:**
  - duplicate customers kept once;
  - null email turns emails off;
  - two first-time updates racing on SQL Server's unique index (`FirstVipUpdate_RacingAnotherRequest...`).
- **Email:**
  - every value HTML-encoded;
  - amounts formatted the same on every server;
  - a round trip through an in-process SMTP server, with and without credentials;
  - bad port settings logged, not thrown;
  - addresses masked in logs.
- **Validation:** each field of create-alert and VIP update requests (400, nothing stored).
- **SignalR:** group by login type, broadcasts reach only the owning agent and admins.
- **Purge (SQL Server):** only alerts expired longer than the retention go, with their attributes and legs; a backlog bigger than a batch goes in one purge; no retention, a negative one, nothing to purge. The schedule on a fake clock (once per interval, not at start-up, off at 0) and failures logged without stopping the worker.
- **Hosting:** Swagger in Development only, a failed start-up migration, CORS origins.
- **SQL scripts** (SQL Server): one per migration, each what EF generates for it, and run twice on an empty database they leave nothing pending.

---

## Docker

```bash
docker build -f alerts-service/Dockerfile -t cog/alerts-service:local .

docker run -p 5040:8080 \
  -e ConnectionStrings__DefaultConnection="..." \
  -e ConnectionStrings__Redis="..." \
  -e Jwt__SecretKey="..." \
  cog/alerts-service:local
```

---

## Kubernetes

Manifests in `k8s/`. The Redis backplane requires a shared Redis instance across all replicas — provided by ElastiCache in production.

---

## Known Issues

| Issue | Cause | Fix |
|---|---|---|
| `IDX10517 The signature key was not found` | .NET 10 JWT bearer defaults to `JsonWebTokenHandler`, which rejects tokens without a `kid` header | Fixed — `UseSecurityTokenValidators = true` in `AddJwtBearer` forces legacy `JwtSecurityTokenHandler` |
| `Cannot generate SSPI context` | `Trusted_Connection=True` fails on localhost SQL Server | Use SQL auth in `appsettings.Development.json`: `User ID=sa;Password=...` |

---

## Architecture Notes

- **Redis backplane** — `AddStackExchangeRedis()` on the SignalR builder enables pub/sub across multiple service instances. All pods in the EKS deployment share one ElastiCache Redis cluster. Redis holds no alert data.
- **Agent groups** — each connected agent joins `agent:{id}`, admins join `admins`. Broadcasts go to the owning agent's group and to admins only; there is no hierarchy fan-out.
- **Alert expiry** — `AlertTicket.ExpiresAt` (UTC) is set at creation; expired alerts are left out of reads. `ExpiredAlertPurgeWorker` (a hosted service) deletes those that expired more than `AlertPurge:RetentionHours` ago, every `AlertPurge:IntervalMinutes`, in batches of `AlertPurge:BatchSize` (`DELETE TOP`, using the `ExpiresAt` index; attributes and legs go by cascade). The first purge runs one interval after start-up. With several replicas each purges; deleting twice is harmless.
- **Email notifications** — MailKit sends a VIP alert once to the agent's configured address. `VipEmailSentAt` records the claim, made by one atomic `UPDATE`. If SMTP then fails the email is logged and not retried: one lost notice is preferred to repeats.
- **CORS** — only origins in `AllowedOrigins` may establish a WebSocket connection. In production this should be the CloudFront distribution domain(s) only.
