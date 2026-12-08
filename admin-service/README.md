# admin-service

System administration API for the COG platform: the backend of admin-ui. Users, roles and permissions are **stored in auth-service** (finding #20, phase 4b); admin-service fronts them for admin-ui and keeps system configuration and its own audit log. Replaces the Admin Delphi desktop and the LoginsRoles Delphi desktop.

**Port:** `5030` (http) / `5031` (https)  
**Database:** `COGDB_Admin` (SQL Server): system configuration and audit log. Users, roles and permissions live in auth-service. Migration `20261207090000_RetireUserAndRoleTables` (finding #20, phase 4b step 4) moved the old `ApplicationUsers`, `Roles`, `Permissions`, `UserRoles` and `RolePermissions` tables, with their rows, to the `admin_backup` schema. They are kept for one release; migration `20261208090000_DropAdminBackupTables` drops them, and the schema if it holds nothing else. That drop has no undo (take a database backup first): rolling back past it is refused with error 50031. While the backups still hold users and were moved less than 7 days ago, the drop refuses with error 50034, so a database that skipped a release keeps them until the next deployment (see [Deploying migrations](#deploying-migrations)). Outside Development the migrations are not applied at startup.

---

## API Endpoints

### Users (facade over auth-service)

Staff logins: auth-service users of type `Employee`. Ids and role ids are auth-service's.

| Method | Route | Policy | auth-service call |
|---|---|---|---|
| `GET` | `/api/users?page=&pageSize=&search=` | CanViewUsers | `GET /api/users?userType=Employee` |
| `GET` | `/api/users/{id}` | CanViewUsers | `GET /api/users/{id}` |
| `POST` | `/api/users` | CanManageUsers | `POST /api/users` (`userType: Employee`) |
| `PUT` | `/api/users/{id}` | CanManageUsers | `PUT /api/users/{id}` (full profile and roles) |
| `POST` | `/api/users/{id}/reset-password` | CanManageUsers | `POST /api/users/{id}/reset-password` |
| `DELETE` | `/api/users/{id}` | CanManageUsers | `DELETE /api/users/{id}` (deactivate) |
| `PUT` | `/api/users/{id}/roles` | CanManageRoles | `PUT /api/users/{id}/roles` (roles only; the profile is kept) |

Users change their own password at auth-service (`PUT /api/users/{id}/password`); admin-service no longer has a `change-password` endpoint.

The facade translates the shape (`username` ↔ `loginName`, `maxAccessLevel` ↔ `maxLevel`, missing profile fields ↔ `""`) and adds two rules of its own:

- **Staff only.** Agent and customer logins answer `404` on every user endpoint here, so admin-ui cannot reset or deactivate them.
- **No granting beyond your own access** (`GrantGuard`). auth-service lets only the Admin role manage users and roles, but it trusts admin-service, whose policies check permissions. So a caller who is not an administrator may add only roles and permissions whose permissions they hold themselves, and never the `Admin` role (`403 ESCALATION`). Roles and permissions already present may stay. Administrators may grant anything.

auth-service enforces the rest (unique login, last administrator, system roles, roles in use).

### Roles (facade over auth-service)

| Method | Route | Policy | auth-service call |
|---|---|---|---|
| `GET` | `/api/roles`, `/api/roles/{id}` | CanManageRoles | same routes |
| `GET` | `/api/roles/permissions` | CanManageRoles | `GET /api/permissions` |
| `POST` | `/api/roles` | CanManageRoles | `POST /api/roles` |
| `PUT` | `/api/roles/{id}` | CanManageRoles | `PUT /api/roles/{id}` |
| `DELETE` | `/api/roles/{id}` | CanManageRoles | `DELETE /api/roles/{id}` |

Permission names are auth-service's (`Users.Manage`, `Wagers.Read`, ...): the names tokens carry.

### Errors from the facade

| Code | Status | Meaning |
|---|---|---|
| `NOT_FOUND` | 404 | No such user (or not a staff login) or role in auth-service |
| `ESCALATION` | 403 | Granting a role or permission beyond the caller's own access |
| `INVALID_REQUEST`, `PERMISSION_NOT_FOUND`, `ROLE_NOT_FOUND` | 400 | auth-service rejected the content (messages included) |
| `DUPLICATE_LOGIN`, `LAST_ADMIN`, `DUPLICATE_ROLE`, `SYSTEM_ROLE`, `ROLE_IN_USE` | 409 | auth-service's rules |
| `AUTH_REJECTED` | 502 | auth-service refused admin-service itself: check the signing key and `TrustedServices` |
| `AUTH_UNAVAILABLE` | 503 | auth-service unreachable, timed out or failed |

Bodies are `{ "error": "...", "code": "..." }`.

### System Configuration

| Method | Route | Auth | Description |
|---|---|---|---|
| `GET` | `/api/config` | Bearer | Get all system configuration values |
| `PUT` | `/api/config/{key}` | Bearer | Update a configuration value |

### Audit Logs

| Method | Route | Auth | Description |
|---|---|---|---|
| `GET` | `/api/audit-logs` | Bearer | Query audit log (filterable by user, entity, date range) |

### Health

| Method | Route | Description |
|---|---|---|
| `GET` | `/health/live` | Liveness probe |
| `GET` | `/health/ready` | Readiness probe |

---

## Roles

Roles live in auth-service: see its README (seeded system roles, and the staff roles
`SuperAdmin`, `Supervisor`, `TicketWriter`, `AgentManager`, `Cashier`, `LinesMaker`, `ReadOnly`
created by its `StaffRoles` migration).

---

## Configuration

`src/appsettings.json`:
```json
{
  "ConnectionStrings": {
    "DefaultConnection": "Server=localhost;Database=COGDB_Admin;..."
  },
  "Jwt": {
    "SecretKey": "CHANGE_ME_IN_PRODUCTION_USE_A_LONG_RANDOM_SECRET",
    "Issuer": "cog-auth-service",
    "Audience": "cog-services"
  },
  "AllowedOrigins": [
    "http://localhost:5173",
    "http://localhost:5175"
  ]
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

### Encrypted settings

A setting saved with `isEncrypted: true` (e.g. `smtp.password`) is stored encrypted, so a copy of the database (backup, replica, dump) does not reveal it. The API never returns it and the audit log never records it: both show `[ENCRYPTED]`. To keep the current value, the editor sends a blank one.

- **Algorithm:** AES-256-GCM with a fresh nonce for each write. The setting's key is bound in, so a value copied onto another row does not decrypt, and an altered one is refused. The stored form is `enc:v1:<key id>:<base64(nonce | ciphertext | tag)>`. The key id is the first 8 hex digits of the SHA-256 of the key; it says which key encrypted the value and does not reveal the key.
- **Key:** `ConfigEncryption__Key`, a base64 256-bit key that is never stored in the database. In AWS, Terraform (`terraform/modules/k8s-secrets`) generates it, keeps it in Secrets Manager (`<name>-admin-config-key`) and mirrors it into the `cog-admin-config-key` Kubernetes secret, which the deployment reads. Locally, `appsettings.Development.json` and docker-compose use a committed development key. The service refuses to start when the key is missing, is not base64, is not 32 bytes, or is the development key outside Development/Testing.
- **Start-up pass:** at each start the service encrypts values marked encrypted that are still in plain text (rows written before this existed, or by `database/seed/05_system_config_defaults.sql`). A failure is logged and does not stop the service; the next start tries again.
- **Rotating the key:**
  1. Put the current key in `ConfigEncryption__PreviousKeys__0`.
  2. Set the new key in `ConfigEncryption__Key`.
  3. Restart. The start-up pass re-encrypts every value with the new key.
  4. Once it logs `Encrypted N stored configuration value(s)`, remove the previous key.

  A value no configured key can decrypt is logged and left as it is; an admin has to enter it again.

No other service reads these values from the database. A consumer would need the same key and `ConfigValueProtector`.

---

## Local Development

```bash
cd src
dotnet ef database update
dotnet run --launch-profile http
# Listening on http://localhost:5030
```

### Ports

| Profile | URL |
|---|---|
| `http` | `http://localhost:5030` |
| `https` | `https://localhost:5031` |

### Swagger UI

Open `http://localhost:5030/swagger`.

To test protected endpoints:
1. Get a token from auth-service: `POST http://localhost:5010/api/auth/login` with `{ "loginName": "admin", "password": "Admin123!" }`
2. Copy **only** the `accessToken` value (the `eyJ...` string — do not include `refreshToken` or surrounding JSON)
3. Click **Authorize** in Swagger and paste just the token (no `Bearer ` prefix)

---

## Testing

193 tests. Run from `modernization/`:

```bash
# Unit tests only (no Docker)
dotnet test admin-service/AdminService.sln --filter "FullyQualifiedName!~Integration"
# Everything, including integration tests (Testcontainers starts SQL Server 2022)
dotnet test admin-service/AdminService.sln
```

**Coverage gate.** CI fails below 90% line or branch coverage. The numbers leave out the shared
libraries, EF migrations and generated code (see `coverage.runsettings`). To check locally:

```bash
dotnet test admin-service/AdminService.sln --settings coverage.runsettings --collect:"XPlat Code Coverage" --results-directory coverage
python3 scripts/check-coverage.py "coverage/**/coverage.cobertura.xml"
```

What the suites cover, beyond the happy paths:
- **Controllers:** each failure code from auth-service maps to its HTTP status (404, 409, 400, 403, 502, 503), and every write passes the signed-in user's id, taken from `ICurrentCaller`.
- **Grant guard:** a non-admin cannot grant Admin or a permission they do not hold, whether by creating, editing or assigning a role. When auth-service cannot list roles or permissions, the grant is refused rather than allowed.
- **auth-service client:**
  - every call's route, verb and body;
  - empty, `null` or malformed bodies;
  - conflicts with and without a code;
  - prose in `detail` is not mistaken for an error code;
  - 401/403 means auth-service refused admin-service itself;
  - other statuses mean auth-service is unavailable.
- **Audit:** a change is audited only after auth-service applies it, and a failed audit write does not undo or fail the change.
- **Encrypted settings:**
  - round trips, including empty and non-ASCII values;
  - a fresh nonce on each write;
  - refusal of values copied from another setting, altered, malformed, or under an unknown key;
  - rotation to a new key;
  - which keys stop start-up;
  - the start-up pass: plain-text rows, old-key rows, an unreadable row, failure and shutdown;
  - end to end on SQL Server: the stored value is ciphertext, and the API never returns it.
- **Contracts:** the JSON field names admin-ui reads for settings, audit entries and roles (`DtoContractTests`).
- **Hosting:**
  - Swagger is served in Development only;
  - a failed start-up migration does not stop the service;
  - CORS allows only the configured origins;
  - the auth-service client's address and timeout.
- **Migrations** (integration): moving the user and role tables to auth-service, with roll-back and the backup tables.
- **Model and migrations:** the EF model is exactly the schema the migrations build (`MigrationSnapshotTests`), so start-up no longer ignores `PendingModelChangesWarning`. Older rows without a setting description or an audit IP address read as blank.
- **SQL scripts:** one per migration, each matching what EF generates for it, and running them twice on a new database leaves nothing to migrate (`SqlScriptsTests`).

---

## Deploying migrations

Outside Development, apply the scripts in [database/migrations/admin-service](../database/migrations/admin-service/) in order with `sqlcmd -b -I` (see [database/README.md](../database/README.md)). Each is the idempotent script EF generates for one migration and records itself in `__EFMigrationsHistory`, so the service treats it as applied. A new migration needs its script: `dotnet ef migrations script <previous> <new> --idempotent`, saved as the next `NNN_<Name>.sql`; a test fails until it is there and matches.

Or apply the EF migrations as one reviewed SQL script, generated from the release's source in CI or on a build machine. The deploy target then needs only `sqlcmd`, not the source code or the EF tool:

```bash
dotnet ef migrations script --idempotent -p admin-service/src -o admin-migrations.sql
# Review admin-migrations.sql and keep it with the release, then:
sqlcmd -S <server> -U <user> -P <password> -d COGDB_Admin -b -I -i admin-migrations.sql
```

- `--idempotent` checks `__EFMigrationsHistory` before each migration, so the same script runs on a database at any earlier migration, and running it twice changes nothing.
- `-b` stops at the first error. Each migration runs in its own transaction, so a refused one leaves the database at the migration before it.
- **DropAdminBackupTables (error 50034).** The drop refuses while `admin_backup` still holds users and was moved less than 7 days ago. This is expected when one deployment applies both `RetireUserAndRoleTables` and the drop: the database stays at `RetireUserAndRoleTables`, and the next release's script drops the backups. To drop them now on purpose, take a backup, run `CREATE TABLE admin_backup.ConfirmEarlyDrop (Id int);` and run the script again. The marker is dropped with the backups.
- `006_DropAdminBackupTables.sql` holds the same check. The earlier hand-written scripts (`001`-`003`, gated by `-v ConfirmDrop=YES`) wrote no EF history and built a different `SystemConfigurations` and `AuditLogs` (nullable columns, `UpdatedByUserId` instead of `UpdatedBy`), so a database built from them has to be built again from these scripts. Copy out any settings or audit entries you need first.

## Docker

```bash
docker build -f admin-service/Dockerfile -t cog/admin-service:local .

docker run -p 5030:8080 \
  -e ConnectionStrings__DefaultConnection="..." \
  -e Jwt__SecretKey="..." \
  cog/admin-service:local
```

---

## Known Issues

| Issue | Cause | Fix |
|---|---|---|
| `IDX10517 The signature key was not found` | .NET 10 JWT bearer defaults to `JsonWebTokenHandler`, which rejects tokens without a `kid` header | Fixed — `UseSecurityTokenValidators = true` in `AddJwtBearer` forces legacy `JwtSecurityTokenHandler` |
| `Cannot generate SSPI context` | `Trusted_Connection=True` fails on localhost SQL Server | Use SQL auth in `appsettings.Development.json`: `User ID=sa;Password=...` |

---

## Architecture Notes

- **Immutable audit log** — `AuditLogs` records `OldValues` and `NewValues` as JSON snapshots. Records are never updated or deleted. The `bigint` PK accommodates high-volume write scenarios.
- **Calls to auth-service** — the `auth-service` HttpClient (`Services:AuthService:BaseUrl`, 15 s timeout) carries admin-service's own short-lived service token (`ServiceTokenHandler`) and the signed-in administrator's login in `X-Cog-Acting-User` (`ActingUserHandler`), so auth-service audits "alice via AdminService". auth-service accepts these calls because `AdminService` is in its `Security:UserAdministration:TrustedServices`.
- **Readiness** — `/health/ready` checks only admin-service's database, not auth-service: an auth-service outage leaves configuration and audit pages working, while user and role calls answer `503 AUTH_UNAVAILABLE`.
- **Audit after a remote change** — the change is applied in auth-service first; if admin-service's audit write then fails, the error is logged with the entry and the request still succeeds (auth-service's audit columns record who made the change).
- **Audit log** — `AuditLogs.UserId` is the acting user's auth-service id and `Username` comes from the same token; migration `20261206100000_AuditLogUsesAuthIds` dropped the foreign key to `ApplicationUsers`. Rows written before it hold admin-service ids.
- **Soft deletes** — deleting a user deactivates it in auth-service, which blocks login and revokes its refresh tokens without losing history.
- **System configuration** — key/value pairs in `SystemConfigurations` replace the hard-coded constants in `Constants.asp` and the Delphi server config file. Changes are applied without a service restart.
