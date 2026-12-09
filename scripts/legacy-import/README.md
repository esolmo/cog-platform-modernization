# Legacy import

**Dev and demo only.** `import-legacy.mjs` copies the legacy web site's data from its SQL Server database (`COGDB`, as the containerized `Cog-web-betting` site runs it) into the modern services. It goes through the services' APIs, so every account is created the way an administrator would create it. Every imported login's password is reset.

```bash
# The legacy site up (Cog-web-betting: docker compose up -d) and the demo up (see demo/README.md)
node --env-file=demo/urls.env scripts/legacy-import/import-legacy.mjs
```

## What it imports

| Legacy (COGDB) | Modern | Matched on a rerun by |
|---|---|---|
| `Agent` + the agent's `Customer` row | accounts-service agent and auth-service login | login name |
| `Customer` rows that are not agents (players), with `CustomerBalance` and limits | accounts-service customer and `CustomerWeb` login | login name |
| `TeaserSpecs`, `TeaserSportSpecs`, `TeaserPayCard` | betting-service teaser | name |
| `CustTeaser` | the player's own teaser list in betting-service | (set every run) |
| `tbGame` open (status `O`) and not started, plus its full-game `GameLine` | betting-service game and lines | sport, teams and start time |

- **Agents:**
  - Masters are created before their agents.
  - Legacy types M, A and S become `Master`, `Agent` and `SubAgent`, with the roles `MasterAgent`, `Agent` and `SubAgent`.
  - A legacy row with no credit ceiling (`ManageCreditLimitMax` 0) gets the type's default: $250,000 and $25,000 per bet for a master, $100,000 and $10,000 for the others.
- **Players:**
  - Legacy amounts are in cents.
  - Credit line: `CustomerBalance.CreditLimit`.
  - Parlay and teaser maximum bets and payouts, and parlay legs: from the `Customer` row.
  - Straight-bet limit: the player's own wager limit, or else the largest internet limit in its max-wager profile.
  - The limits are set again on every run, so they follow the legacy database.
- **Teasers:**
  - Sides (`S`) and totals (`L`) of the sports betting-service knows.
  - The pay card's `MoneyLine:ToBase` ratio becomes American odds: 10:11 is −110, 18:10 is +180.
  - Ties: 0 push, 1 win, 2 loss.
  - The legacy site offers a player only the teasers in its `CustTeaser` list, so each imported player gets that list as its own.
- **Games:**
  - Team1 is the visitor and Team2 the home team.
  - The legacy spread is the favourite's (`FavoredTeamID`); betting-service keeps the home team's.
  - Times are converted from the legacy zone to UTC.
  - Sport mapping: Football to NFL (NCAAF for college), Basketball to NBA (NCAAB for college), Baseball to MLB, Hockey to NHL, Soccer to SOC, Boxing/MMA to FIGHT, Tennis to TEN, Golf to GOLF.
  - The lines are set again on every run.

Inactive agents and players are not imported. Neither are players under an agent that wasn't imported, nor games of a sport betting-service doesn't have. Each is logged with the reason.

## What doesn't carry over

- **Spread prices:** betting-service has one price for both sides of a spread. It takes the home side's (`SpreadAdj2`).
- **Soccer draws:** money lines are two-way. The three-way draw price (`MoneyLineDraw`) is left out.
- **Periods:** only the full game (period 0) is imported. Halves and quarters are not.
- **Settled history:** graded wagers, transactions and balances are not imported. The containerized legacy database has no real data; its demo rows come from `Cog-web-betting/container/db`.

## Settings

| Variable | Default | Meaning |
|---|---|---|
| `IMPORT_PASSWORD` | `P@ssw0rd!` | Password set on every imported login |
| `LEGACY_SQL_CONTAINER` | `cog-legacy-web-sqlserver-1` | Legacy SQL Server container (`docker exec`) |
| `LEGACY_SA_PASSWORD` | `Cog-web-betting/.env.example`'s | Its `sa` password |
| `LEGACY_SQLCMD` | – | A full sqlcmd command line instead of `docker exec` |
| `LEGACY_DB` | `COGDB` | Database |
| `LEGACY_TIMEZONE` | `Eastern Standard Time` | Zone the legacy times are kept in, as SQL Server names it (the site's `America/New_York`) |
| `AUTH_URL`, `ACCOUNTS_URL`, `BETTING_URL` | `dotnet run` ports | The modern services (`demo/urls.env` has the demo's) |

The import only reads the legacy database.

## Tests

`node --test "scripts/**/*.test.mjs"` (CI runs it in the E2E workflow).
- `legacy-mapping.test.mjs`: the mapping rules and the sqlcmd reader.
- `import-legacy.test.mjs`: the whole import against an in-memory stand-in for the services, including that a second run creates nothing.
