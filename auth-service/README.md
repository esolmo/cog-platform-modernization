# auth-service

JWT authentication and user management service for the COG platform. Issues short-lived access tokens (15 min) and long-lived refresh tokens (7 days, stored in Redis). Replaces the legacy Delphi GUID session system and BitPermission bitmask authorization.

**Port:** `5010` (http) / `5011` (https)  
**Database:** `COGDB_Auth` (SQL Server)  
**Cache:** Redis (refresh token storage)

---

## API Endpoints

### Authentication

| Method | Route | Auth | Description |
|---|---|---|---|
| `POST` | `/api/auth/login` | None | Authenticate and receive access + refresh tokens |
| `POST` | `/api/auth/refresh` | None | Rotate refresh token and get new access token |
| `POST` | `/api/auth/logout` | None | Revoke refresh token |
| `GET` | `/api/auth/me` | Bearer | Get current user info from token |

### Users, roles and permissions

auth-service is the only store of users, roles and permissions (finding #20, phase 4): tokens
are built from it. admin-service will front these endpoints for admin-ui.

| Method | Route | Roles | Description |
|---|---|---|---|
| `GET` | `/api/users?page=&pageSize=&search=` | Admin, MasterAgent¹, trusted service | List users; `search` matches login, e-mail and names |
| `GET` | `/api/users/{id}` | self, Admin, MasterAgent¹, trusted service | Get one user |
| `POST` | `/api/users` | Admin, MasterAgent¹, trusted service | Create a user (master agents: limited roles, no domain link) |
| `PUT` | `/api/users/{id}` | Admin, trusted service | Replace profile, active flag and, when `roleIds` is given, the roles |
| `POST` | `/api/users/{id}/reset-password` | Admin, trusted service | Set a new password without the current one; ends all sessions |
| `PUT` | `/api/users/{id}/password` | self, Admin | Change own password (needs the current one) |
| `PUT` | `/api/users/{id}/roles` | Admin, trusted service | Replace the roles only (`roleIds`, `[]` removes all); the profile is kept |
| `POST` / `DELETE` | `/api/users/{id}/roles/{roleId}` | Admin | Add or remove one role |
| `DELETE` | `/api/users/{id}` | Admin, trusted service | Deactivate (soft delete) and revoke refresh tokens |
| `GET` | `/api/roles`, `/api/roles/{id}` | Admin, trusted service | Roles with permissions and user counts |
| `POST` | `/api/roles` | Admin, trusted service | Create a role with permissions |
| `PUT` | `/api/roles/{id}` | Admin, trusted service | Replace description, active flag and permissions |
| `DELETE` | `/api/roles/{id}` | Admin, trusted service | Delete an unused, non-system role |
| `GET` | `/api/permissions` | Admin, trusted service | All permissions, by category |

¹ A master agent sees and reads only the logins it created, and may create only Agent,
SubAgent and CustomerWeb logins without a domain link.

**Staff roles.** Migration `20261206090000_StaffRoles` adds the roles only admin-service used to
have (owner's decision, finding #20 phase 4b), with auth-service permissions:

| Role | Permissions |
|---|---|
| `SuperAdmin` | all 20 permissions |
| `Supervisor` | `Wagers.Read`, `Lines.Read`, `Accounts.Read`, `Agents.Read`, `Reports.View`, `Reports.Export` |
| `TicketWriter` | `Wagers.Create`, `Wagers.Read`, `Lines.Read`, `Accounts.Read` |
| `AgentManager` | `Accounts.Read/Write/Deposit/Withdraw`, `Agents.Read/Manage`, `Wagers.Read` |
| `Cashier` | `Accounts.Read`, `Accounts.Deposit`, `Accounts.Withdraw` |
| `LinesMaker` | `Lines.Read`, `Lines.Write`, `Lines.Shade`, `Wagers.Read` |
| `ReadOnly` | `Wagers.Read`, `Lines.Read`, `Accounts.Read`, `Agents.Read`, `Reports.View` |

They are not system roles (no code refers to them): administrators may edit, deactivate or delete
them. A role that already exists by name is left as it is. `SuperAdmin` carries every permission
but is not the `Admin` role, so endpoints that require the role itself (`[Authorize(Roles = "Admin")]`)
still need `Admin`. Rolling the migration back refuses (`THROW 50030`) while users hold these roles.

`GET /api/users?userType=Employee` narrows the list to staff logins (admin-ui uses it).

**Trusted services.** Every service can mint a service token (they share the signing key), so a
service token is accepted here only from the services listed in
`Security:UserAdministration:TrustedServices` (default `AdminService`, `AccountsService`: the
application names that service tokens carry). Any other service gets 403.

Rules:

- **Last administrator.** Removing the Admin role from, or deactivating, the last active
  administrator is refused with `409 LAST_ADMIN`. Those changes run under one SQL Server
  application lock (`auth:admin-membership`), so two administrators demoting each other at the
  same time cannot both succeed.
- **Full replacement.** `PUT` bodies are complete: `isActive` is required on users and roles, and
  `permissionIds` on roles (send `[]` to remove all). A missing field is a 400, never "inactive"
  or "no permissions".
- **System roles** (the seeded roles that code refers to by name) cannot be deleted or
  deactivated (`409 SYSTEM_ROLE`). Their description and permissions can change.
- **Roles in use** cannot be deleted (`409 ROLE_IN_USE`); deactivate them instead.
- **Inactive roles** grant nothing: they are left out of tokens and of `roles`/`permissions` in
  responses. Role and permission changes reach a user at the next login or token refresh.
- **Acting user.** A service calling on behalf of a person sends the person's login in
  `X-Cog-Acting-User`; audit columns then read `alice via admin-service`. The header is
  honoured only with a service token.

### Login history

Every successful sign-in is recorded in `LoginRecords` (user, user type, accounts-service id, IP address, time; migration `LoginRecords`, script `007_LoginRecords.sql`). The address is the connection's, or the client's from `X-Forwarded-For` when `Security:TrustForwardedHeaders` is on. IPv4-mapped IPv6 is stored as plain IPv4; a sign-in with no usable address is not recorded. A token refresh adds a row too, but only when the address differs from the user's last one, so a session that moves to another network is seen without a row every 15 minutes. Failed sign-ins are not recorded here; they only count towards the lockout.

| Method | Route | Auth | Description |
|---|---|---|---|
| `POST` | `/api/login-history/customer-ips` | Service token from a service in `Security:LoginHistory:Readers` (default `AccountsService`) | Body `{ customerIds, since }` (at most 10,000 ids). For each customer and address since then: `logins`, `firstAt`, `lastAt`. accounts-service's IP Checker uses it and decides which players an agent sees; every other caller gets 403 |

### Health

| Method | Route | Description |
|---|---|---|
| `GET` | `/health/live` | Liveness probe |
| `GET` | `/health/ready` | Readiness probe (checks DB + Redis) |

---

## Token Structure

**Access token** (JWT, 15 min):
```json
{
  "sub": "42",
  "name": "agent1",
  "roles": ["Agent", "TicketWriter"],
  "domainEntityId": 7,
  "iss": "cog-auth-service",
  "aud": "cog-services"
}
```

**Refresh token**: opaque UUID stored in Redis with TTL = 7 days. Single-use — each refresh rotates to a new token.

---

## Configuration

`src/appsettings.json`:
```json
{
  "ConnectionStrings": {
    "DefaultConnection": "Server=localhost;Database=COGDB_Auth;...",
    "Redis": "localhost:6379"
  },
  "Jwt": {
    "SecretKey": "CHANGE_THIS_IN_PRODUCTION_MIN_32_CHARS",
    "Issuer": "cog-auth-service",
    "Audience": "cog-services",
    "AccessTokenExpiryMinutes": 15,
    "RefreshTokenExpiryDays": 7
  }
}
```

| Variable | Description |
|---|---|
| `ConnectionStrings__DefaultConnection` | SQL Server connection string |
| `ConnectionStrings__Redis` | Redis connection string |
| `Jwt__SecretKey` | HMAC-SHA256 signing key — see **JWT Secret Key** section below |
| `Jwt__AccessTokenExpiryMinutes` | Access token TTL (default: 15) |
| `Jwt__RefreshTokenExpiryDays` | Refresh token TTL (default: 7) |
| `Security__LoginHistory__Readers__0` | Services allowed to read the login history (default: `AccountsService`) |

In production these are injected via Kubernetes secrets (see `k8s/deployment.yaml`).

### JWT Secret Key

**Requirements:** minimum 32 bytes (256 bits) for HMAC-SHA256. The same key must be used by **all services** that validate tokens (auth-service signs, all others validate).

**Generate a key:**
```powershell
# PowerShell
[Convert]::ToBase64String((1..32 | ForEach-Object { [byte](Get-Random -Max 256) }))
```

**Local dev** — set in `appsettings.Development.json` (never committed to source control):
```json
{
  "Jwt": {
    "SecretKey": "6UZhMYYN1EqSmi7rtNvpRBS46WsNbVuYZwXzNft7h8c="
  }
}
```

**Production** — store in AWS Secrets Manager and inject as `Jwt__SecretKey` environment variable. Never put the real key in any `appsettings.json` file.

---

## Local Development

### Prerequisites
- .NET 10 SDK
- SQL Server (local or Docker)
- Redis (local or Docker)

### Run
```bash
# Start dependencies
docker run -d -e ACCEPT_EULA=Y -e "SA_PASSWORD=Dev_Password123!" \
  -p 1433:1433 --name cog-sql mcr.microsoft.com/mssql/server:2022-latest
docker run -d -p 6379:6379 --name cog-redis redis:alpine

# Configure local connection string (uses SQL auth, not Windows auth)
# src/appsettings.Development.json:
# "DefaultConnection": "Server=localhost,1433;Database=COGDB_Auth;User Id=sa;Password=Dev_Password123!;TrustServerCertificate=True;"

# Apply migrations (seeds roles + default admin user)
cd src
dotnet ef database update

# Start service
dotnet run --launch-profile http
# Listening on http://localhost:5010
```

### Ports

| Profile | URL |
|---|---|
| `http` | `http://localhost:5010` |
| `https` | `https://localhost:5011` |

### Swagger UI

Open `http://localhost:5010/swagger`.

To test protected endpoints:

1. Expand `POST /api/auth/login` → **Try it out** → send:
   ```json
   { "loginName": "admin", "password": "Admin123!" }
   ```
2. From the response body, copy **only** the `accessToken` value — the long `eyJ...` string. Stop before the closing `"`. Do **not** copy `refreshToken` or any surrounding JSON.
3. Click **Authorize** (top right), paste **just the token** (no `Bearer ` prefix — Swagger adds it automatically with the `Http` scheme).

> **Common mistake:** pasting the entire JSON response instead of just the token value causes `invalid_token` errors.

The `admin` / `Admin123!` account (Admin role) exists only in **Development**: start-up creates it there after migrating (`Data/AdminSeeding.cs`). No migration or SQL script creates it; `SeedAdminUser` is now empty.

Outside Development, start-up:

1. deactivates an active `admin` that still has the published password `Admin123!` (a database built by the old migration or script), and revokes its refresh tokens;
2. creates a first administrator when `BootstrapAdmin:LoginName` and `BootstrapAdmin:Password` are set and no active user holds the Admin role. The password must be at least 12 characters and not `Admin123!`; an existing login name is never taken over.

On EKS both settings come from the optional secret `cog-auth-bootstrap-admin` (keys `login-name`, `password`):

```bash
kubectl -n cog create secret generic cog-auth-bootstrap-admin   --from-literal=login-name=ops-admin --from-literal=password='<a strong password>'
kubectl -n cog rollout restart deployment/auth-service
# after signing in once:
kubectl -n cog delete secret cog-auth-bootstrap-admin
```

### Database schema

In Development the service applies its EF migrations at start-up. Elsewhere, run the scripts in [database/migrations/auth-service](../database/migrations/auth-service/) in order with `sqlcmd -b -I` (see [database/README.md](../database/README.md)).

- Each script is the idempotent script EF generates for one migration. It records itself in `__EFMigrationsHistory`, so the service treats it as applied.
- A new migration needs its script: `dotnet ef migrations script <previous> <new> --idempotent`, saved as the next `NNN_<Name>.sql`. A test fails until the script is there and matches.
- `003_SeedAdminUser.sql` only records the (now empty) `SeedAdminUser` migration; it creates no login. Create the first administrator with `BootstrapAdmin:*` (above).
- The previous hand-written `001_InitialCreate.sql` built ASP.NET Identity tables (`AspNetUsers` and the rest), not the schema the service uses, and had no roles or EF history. A database built from it can't be used: drop it and build it again from these scripts.

### Known Issues

| Symptom | Cause | Fix |
|---|---|---|
| `dotnet run` hangs silently | SQL Server or Redis unreachable on startup | Start Docker containers first; migration errors are caught and logged — service still starts |
| `Cannot generate SSPI context` | `Trusted_Connection=True` fails Windows auth against localhost | Use SQL auth (`User Id=sa;Password=...`) in `appsettings.Development.json` |
| `PendingModelChangesWarning` on `dotnet ef database update` | Model changed since last migration | Run `dotnet ef migrations add <Name>` before updating |
| `Violation of PRIMARY KEY` on migration | Duplicate seed data in a new migration | Remove `InsertData` calls that duplicate rows already inserted by an earlier migration |
| Port already in use | Previous `dotnet run` process still alive | Kill it: `taskkill /F /IM dotnet.exe` (Windows) or `pkill dotnet` (Linux/Mac) |

---

## Testing

191 tests. Run from `modernization/`:

```bash
# Unit tests only (no Docker)
dotnet test auth-service/AuthService.sln --filter "FullyQualifiedName!~Integration"
# Everything, including integration tests (Testcontainers starts SQL Server 2022 + Redis 7)
dotnet test auth-service/AuthService.sln
```

**Coverage gate.** CI fails below 90% line or branch coverage. Shared libraries and EF migrations
are left out of the numbers (see `coverage.runsettings`). To check locally:

```bash
dotnet test auth-service/AuthService.sln --settings coverage.runsettings   --collect:"XPlat Code Coverage" --results-directory coverage
python3 scripts/check-coverage.py "coverage/**/coverage.cobertura.xml"
```

What the suites cover, beyond the happy paths:
- **Login and refresh:** wrong password, unknown or inactive user, the per-login lockout (and that it fails open when Redis is down), refresh-token rotation, reuse detection, and two refreshes racing with one token (all sessions revoked).
- **Rate limiting:** the per-IP limit, a separate limit per forwarded client behind a trusted proxy, and a forged `X-Forwarded-For` that buys nothing when no proxy is trusted.
- **Users and roles:**
  - every controller outcome mapped to its status (404, 409, 403, 400);
  - who may read, create and change whom (self, admin, trusted service, master agent);
  - the acting-user audit name;
  - the last-admin guard;
  - password-change rules;
  - a role created concurrently under the same name.
- **Startup:** Swagger only in Development, health endpoints.
- **SQL scripts:** one per migration, each matching what EF generates for it, and running them twice on a new database leaves nothing to migrate (`SqlScriptsTests`).

---

## Docker

```bash
# Build (run from modernization/ root — Dockerfile copies shared/domain)
docker build -f auth-service/Dockerfile -t cog/auth-service:local .

# Run
docker run -p 5001:8080 \
  -e ConnectionStrings__DefaultConnection="..." \
  -e ConnectionStrings__Redis="..." \
  -e Jwt__SecretKey="..." \
  cog/auth-service:local
```

The image uses a non-root user (`appuser`) and exposes port `8080` internally.

---

## Kubernetes

Manifests are in `k8s/`:
- `deployment.yaml` — 2 replicas, resource limits, liveness/readiness probes
- `service.yaml` — NodePort service (node port 30010, the ALB target; see `terraform/README.md`)
- `hpa.yaml` — Horizontal Pod Autoscaler (2–10 replicas on CPU)

Secrets are read from the `cog-auth-secret` Kubernetes Secret (provisioned by Terraform via AWS Secrets Manager).

---

## Architecture Notes

- **Soft deletes** — users are never hard-deleted; `IsActive = false` blocks login.
- **Role-based claims** — roles are embedded in the JWT so downstream services can authorize without a DB call.
- **Refresh token rotation** — every refresh issues a new token and invalidates the old one. Reuse of a revoked token triggers revocation of the entire token family (compromise detection).
- **Password hashing** — BCrypt with cost factor 12.
- **Migrations** — EF Core migrations under `src/Migrations/`. Run `dotnet ef migrations add <Name>` from `src/` to add new migrations.
