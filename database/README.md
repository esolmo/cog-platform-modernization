# Database Migrations & Seed Data

## Structure

```
database/
├── migrations/
│   ├── auth-service/            (generated from the EF migrations)
│   │   ├── 001_InitialCreate.sql   — Users, Roles, Permissions, RolePermissions, UserRoles, RefreshTokens; system roles
│   │   ├── 002_SyncModel.sql       — drops the IsActive defaults
│   │   ├── 003_SeedAdminUser.sql   — empty now (no admin login; see auth-service README)
│   │   ├── 004_RefreshTokenRevocationConcurrency.sql — no schema change; records the migration
│   │   ├── 005_UserProfileAndSystemRoles.sql — user first and last names, Roles.IsSystemRole
│   │   ├── 006_StaffRoles.sql      — the staff roles admin-service used to have
│   │   └── 007_LoginRecords.sql    — one row per successful sign-in and its IP address (IP Checker)
│   ├── accounts-service/        (generated from the EF migrations)
│   │   ├── 001_InitialCreate.sql   — Agent, Customer, CustomerBalance, CustomerLimits, CustomerTransaction
│   │   ├── 002_SyncModel.sql       — drops leftover column defaults
│   │   ├── 003_AddAgentCommissionAndCustomerExtensions.sql — commissions, casino limits, distributions, comments, free play, permissions
│   │   └── 004_LedgerAndBalanceConcurrency.sql — the LedgerOperation ledger, balance concurrency token
│   ├── alerts-service/
│   │   ├── 001_InitialCreate.sql   — alert tickets, legs and attributes, VIP settings and customers (generated from the EF migration)
│   │   └── 002_AddVipEmailSentAt.sql — when each VIP alert's e-mail was sent
│   ├── admin-service/           (generated from the EF migrations)
│   │   ├── 001_InitialCreate.sql   — SystemConfigurations, AuditLogs and the old user/role tables
│   │   ├── 002_AddUsernameToAuditLog.sql — AuditLogs.Username
│   │   ├── 003_AddMissingColumns.sql — user and role-assignment audit columns
│   │   ├── 004_AuditLogUsesAuthIds.sql — the audit log keeps auth-service ids (no foreign key)
│   │   ├── 005_RetireUserAndRoleTables.sql — moves the user/role tables to admin_backup
│   │   └── 006_DropAdminBackupTables.sql — drops them one release later (refuses 50034 within 7 days while they hold users)
│   ├── lottery-service/         (generated from the EF migrations)
│   │   ├── 001_InitialCreate.sql   — LotteryGames, DrawingDetails, LotteryTickets, LotteryPickEntries; Pick 3 / Pick 4
│   │   ├── 002_WidenTicketDescription.sql — LotteryTickets.Description becomes nvarchar(4000)
│   │   ├── 003_AddTicketGrading.sql — winning numbers, ticket status, payout (rollback refuses 50041)
│   │   ├── 004_AddResultCorrections.sql — result versions and correction history (rollback refuses 50042)
│   │   └── 005_AddGamePrizes.sql   — prize multipliers per game (rollback refuses 50043)
│   ├── casino-service/
│   │   ├── 001_InitialCreate.sql   — CasinoPlayers, CasinoTransactions (generated from the EF migration)
│   │   └── 002_FilterUnnumberedDocumentNumber.sql — the DocumentNumber index ignores 0
│   └── betting-service/         (generated from the EF migrations)
│       ├── 001_InitialCreate.sql   — sport types, games, periods, lines, wagers; the sport type rows
│       ├── 002_AccountsServiceIds.sql — wagers and shades use accounts-service ids (refuses 50020 while they hold rows)
│       ├── 003_DropAccountsCopies.sql — drops betting's agent and customer copies (refuses 50022 on old transactions)
│       ├── 004_AddPointsAtTimeOfWager.sql — the spread/total each wager leg was accepted at
│       ├── 005_AddTeaserAndIfBetTerms.sql — teaser terms, if-bet continue-on-push, leg order and amounts
│       ├── 006_AddTeaserSpecs.sql — the teasers offered: points by sport, pay card
│       ├── 007_AddCustomerTeasers.sql — teasers per customer, base offering
│       ├── 008_AllowUnpricedTeaserLegs.sql — a teaser leg may have no price (LineAtTimeOfWager NULL)
│       └── 009_AddWagerPlacedBy.sql — the login that placed each wager (customer, agent or ticket writer)
└── seed/
    ├── 01_sport_types.sql           — Legacy sport type codes (FB, BB, BL, etc.) — shared/legacy use
    ├── 04_lottery_games.sql         — Pick 3 / Pick 4 games + 7-day rolling drawings
    ├── 05_system_config_defaults.sql — Platform configuration defaults
    └── 06_betting_sport_types.sql   — Sport types for COGDB_Betting (NFL, NBA, MLB, etc.)
```

## Running Migrations

Every migration script is the idempotent script EF generates for one of the service's migrations: it runs only if `__EFMigrationsHistory` doesn't list that migration, then records it, so it is safe to re-run and the service treats it as applied. Run them in order, with `sqlcmd -b -I`. Each service's `SqlScriptsTests` fails if a migration has no script or a script differs from what EF generates; add a new one with `dotnet ef migrations script <previous> <new> --idempotent`, saved as the next `NNN_<Name>.sql`.

### Development (run in order per service)

```sql
-- 1. Create databases (once)
CREATE DATABASE COGDB_Auth;    -- the name auth-service is configured with
CREATE DATABASE CogAccounts;
CREATE DATABASE COGDB_Admin;   -- the name admin-service is configured with
CREATE DATABASE CogLottery;
CREATE DATABASE COGDB_Betting;
CREATE DATABASE COGDB_Casino;
CREATE DATABASE COGDB_Alerts;   -- the name alerts-service is configured with

-- 2. Run per-service migrations
USE COGDB_Auth;    EXEC sp_executesql N'...'; -- or run file via sqlcmd
USE CogAccounts;   -- etc.

-- 3. Run seed data (against COGDB_Admin and CogLottery)
-- Roles and permissions are seeded by auth-service's EF migrations (finding #20, phase 4b).
USE CogLottery;
-- run 04_lottery_games.sql

-- run 05_system_config_defaults.sql against COGDB_Admin
```

### Via sqlcmd (recommended for CI)

```bash
# Auth service schema (generated from its EF migrations; -I is required).
# No script creates a login: the first administrator comes from auth-service's BootstrapAdmin:* settings.
for f in migrations/auth-service/*.sql; do
  sqlcmd -S $DB_HOST -U $DB_USER -P $DB_PASS -d COGDB_Auth -b -I -i "$f" || break
done

# Accounts service schema (generated from its EF migrations; -I is required)
for f in migrations/accounts-service/*.sql; do
  sqlcmd -S $DB_HOST -U $DB_USER -P $DB_PASS -d CogAccounts -b -I -i "$f" || break
done

# Admin service schema (generated from its EF migrations; -I is required).
# Run the auth-user reconciliation (see "Repair scripts") before 005. 006 refuses (50034) while
# the admin_backup tables hold users and were moved less than 7 days ago: run it with the next release.
for f in migrations/admin-service/*.sql; do
  sqlcmd -S $DB_HOST -U $DB_USER -P $DB_PASS -d COGDB_Admin -b -I -i "$f" || break
done

# Lottery service schema (generated from its EF migrations; -I is required)
for f in migrations/lottery-service/*.sql; do
  sqlcmd -S $DB_HOST -U $DB_USER -P $DB_PASS -d CogLottery -b -I -i "$f" || break
done

# Seed data
sqlcmd -S $DB_HOST -U $DB_USER -P $DB_PASS -d CogLottery \
  -i seed/04_lottery_games.sql   # the scripts already add the games; this adds the drawings
sqlcmd -S $DB_HOST -U $DB_USER -P $DB_PASS -d COGDB_Admin \
  -i seed/05_system_config_defaults.sql

# Betting service schema (generated from its EF migrations; -I is required) + sport type seed
for f in migrations/betting-service/*.sql; do
  sqlcmd -S $DB_HOST -U $DB_USER -P $DB_PASS -d COGDB_Betting -b -I -i "$f" || break
done
sqlcmd -S $DB_HOST -U $DB_USER -P $DB_PASS \
  -i seed/06_betting_sport_types.sql   # uses USE COGDB_Betting internally; the scripts already add these rows

# Casino service schema (generated from its EF migrations; -I is required)
sqlcmd -S $DB_HOST -U $DB_USER -P $DB_PASS -d COGDB_Casino -b -I \
  -i migrations/casino-service/001_InitialCreate.sql
sqlcmd -S $DB_HOST -U $DB_USER -P $DB_PASS -d COGDB_Casino -b -I \
  -i migrations/casino-service/002_FilterUnnumberedDocumentNumber.sql

# Alerts service schema (generated from its EF migrations; -I is required)
sqlcmd -S $DB_HOST -U $DB_USER -P $DB_PASS -d COGDB_Alerts -b -I \
  -i migrations/alerts-service/001_InitialCreate.sql
sqlcmd -S $DB_HOST -U $DB_USER -P $DB_PASS -d COGDB_Alerts -b -I \
  -i migrations/alerts-service/002_AddVipEmailSentAt.sql
```

## EF Core Migrations (in-app)

Each service also drives its schema via EF Core; in Development it applies its migrations at start-up. The SQL files above are the same migrations as scripts, for environments where the service doesn't migrate itself and for reviewing a release's schema changes.

To deploy the EF migrations, generate one idempotent script per service from the release's source, review it, and apply it with `sqlcmd -b -I`. The deploy target needs no source code or EF tool. The script runs as a few large batches, and SQL Server compiles a whole batch before running it, so raw SQL in a migration that uses a column added in the same migration must go through `EXEC(N'...')`; otherwise the script fails on a new database with "Invalid column name" even though the service's own start-up migration works. For example, for admin-service:

```bash
dotnet ef migrations script --idempotent -p modernization/admin-service/src -o admin-migrations.sql
sqlcmd -S $DB_HOST -U $DB_USER -P $DB_PASS -d COGDB_Admin -b -I -i admin-migrations.sql
```

For the admin-service migrations, see [admin-service: Deploying migrations](../admin-service/README.md#deploying-migrations), including the release gate on `DropAdminBackupTables` (error 50034).

To generate fresh EF Core migrations:

```bash
cd modernization/accounts-service/src
dotnet ef migrations add InitialCreate --output-dir Migrations

cd modernization/admin-service/src
dotnet ef migrations add InitialCreate --output-dir Migrations
# etc.
```

## Naming Conventions

- Migration files: `NNN_PascalCaseName.sql` (three-digit prefix for ordering)
- Seed files: `NN_snake_case_description.sql`
- All scripts are T-SQL (SQL Server syntax) for AWS RDS SQL Server SE 15.x

## E2E / Dev Fixtures (`seed/e2e/`)

Dev/CI-only data. **Never run against a shared or production database.**

- `seed/e2e/01_reports_legacy_compat.sql` creates a minimal stand-in for the legacy `COGDB` that reports-service queries (same procedure/table names and result columns), plus the rows `reports-ui/e2e` asserts on. It refuses to run if `dbo.Agent` exists, which means a real legacy COGDB.

Cross-service fixtures (agent1, seedcust1, the NFL game/line) are created through the service APIs by `scripts/e2e/seed.mjs`. That script also applies `04_lottery_games.sql`, `06_betting_sport_types.sql` and the file above. See the root README, "Seed development / E2E data".

## Repair scripts (`database/repair/`)

One-off data fixes. Each script starts with a comment that says what it fixes and how to run it.
They are dry-run by default (`Apply=0`) and idempotent.

| Script | Fixes |
| --- | --- |
| `2026-12_auth-user-reconciliation.sql` | admin-service and auth-service user stores that drifted apart (finding #20, phase 4). Reports every difference; auth-service wins. `Apply=1` creates admin-only users in auth-service as **inactive with an unusable password** (an administrator activates them and resets the password) and fills empty e-mail/name fields. Run it, have the project owner review the report, then apply, before admin-service becomes a facade. `AdminSchema` is `dbo`, or `admin_backup` once `RetireUserAndRoleTables` (script `005`) has moved the tables. It cannot run after `DropAdminBackupTables` (script `006`). |
| `2026-12_lottery-ticket-play-date-audit.sql` | Lottery tickets sold before PRs #16/#18 whose `DateToPlay` / `EventDate` name another day than their drawing. Lists them (old and new values); `Apply=1` sets both to the drawing's own date and time and fixes the date in the description. No money moves (the price does not depend on the date). Run before ticket grading is built. Variables: `LotteryDb`, `Apply`. |
