# betting-ui

Web betting single-page application for the COG platform. Guides the bettor through Sport Selection → Game Selection → Wager Entry → Confirmation. Replaces both the Classic ASP `Cog-web-betting` pages and the BetMaker Delphi desktop client.

**Dev server:** `http://localhost:5173`  
**Tech:** React 18, TypeScript (strict), Vite, TanStack Query v5, Zustand, React Hook Form, Zod, Tailwind CSS

---

## Pages & Flow

```
/login
  └── /sports                    ← Sport selection grid (a player goes straight to the first sport)
        └── /sports/:sportId/games  ← The board: games by day, spread / total / moneyline prices
              └── /wager/new     ← Wager slip page (staff and agents name the customer here)
                    └── /wager/confirm  ← Quote at the customer's prices, then place
/bets                            ← My Bets (players): open bets, and settled bets by week and day
/account                         ← Account (players): balance, pending, available, limits, this week, reports
/account/activity                ← Account activity (players): all postings, or the non-wager ones, by period
/wagers/pending                  ← Pending wagers list with cancel (agents for their tree; Admin and
                                   staff with Wagers.Read enter the agent to review)
/shades                          ← Line shades: an agent's offered lines and its own shade
                                   (master agents and agents for their own tree; LinesManager, Admin,
                                   staff with Lines.Shade any agent)
/admin/games                     ← Games Manager (LinesManager, Admin set up games; a LinesMaker
                                   sets lines on them; grading needs LinesManager, Admin or Wagers.Grade)
```

### Two layouts

- **Players** (customer logins) get the sportsbook (`PlayerLayout`): a COG top bar, the sports
  as tabs, the board, and the bet slip on the right. On a screen narrower than 1024px the slip is
  a drawer opened from the bottom bar. A placed bet returns to the board, which says so and links to My Bets.
- **Staff and agents** keep the sidebar (`MainLayout`). They use the same board; their picks go
  to the wager slip page (`/wager/new`, the sidebar's Wager Slip), where they name the customer.

On the board a picked price stays lit, and clicking it again takes it off the slip. A game
period takes one pick: a second price on it replaces the first. The slip form (`WagerSlip`) is
shared by the slip page and the player's panel, so both apply the same rules.

The player's slip opens with the **bet types** as tabs (Straight, Parlay, Teaser, If Bet,
Reverse, Action Reverse; the legacy Straights / Parlays / Teasers menu), shown even before
the first pick. Under them a line says how the type is played and its maximum from
accounts-service (`GET /api/customers/{id}/wager-limits`): e.g. "Pick 2 to 6 plays; every one
must win. Max $200.00 a bet. Payout up to $10,000.00." **Clear** takes the picks off and keeps
the type. Above the board a player sees its straight maximums (**Max wager · Spread · Moneyline
· Total**, as the legacy board header does); accounts-service has one straight maximum for all
three. A maximum of 0 (no limit) is not shown. betting-service still enforces every limit when
the bet is quoted.

**Several straights at once** (the legacy board's amount box on every line and its "Your Current
Wagers" page): on Straight, each pick on the slip has its own **Risk** amount. A single straight is
confirmed as before. Two or more go to a confirmation (`StraightBetsConfirmation`) that quotes
each pick as its own straight and lists each bet's risk and to-win with the totals; **Place N Bets**
sends them one by one, each with its own idempotency key (betting-service takes one play per
straight). If one is refused, the bets already placed leave the slip and the page says which one
stopped and why; pressing again places only the rest, with the same keys, so none is placed
twice. The board then says "3 bets placed: #55, #56, #57". The staff slip page works the same way.

**My Bets** (`/bets`, players only) replaces the legacy pending list (`AlICPlayerPending.asp`)
and daily figures (`AlDailyFigure.asp`):

- **Open:** the pending bets, with their plays, stake and to-win, and what is at risk in total.
  The list is re-read every 30 seconds, so a graded game takes its bets off. Today / This week /
  All narrow it by when the bet was placed (`?range=today|week`).
- **Settled:** one week at a time, Monday to Sunday in the player's time. Each day shows its bets
  and what it came to (payout less stake), with the week's total. Picking a day lists only its
  bets. Bets are dated by when they were graded. Last 4 weeks and Last 90 days
  (`?view=settled&range=4w|90d`) show each week's figure and every bet in the stretch.

**Account** (`/account`, players only) replaces the legacy header figures and `AlDetails.asp`.
The top bar shows Balance, Pending and Available on every page (re-read every minute and right
after a bet is placed). The Account page adds the credit limit, the wager limit (the most one
bet may risk), free play when there is any, and this week's figure from the settled bets.

Its **Reporting** box keeps the legacy `AlDetails.asp` reports, each a link to its page and period:

| Report | Periods | Opens |
|--------|---------|-------|
| All activity | This week, Last 4 weeks, Last 90 days | `/account/activity?range=…` |
| Non-wager actions | Last 4 weeks, Last 90 days | `/account/activity?kind=non-wager&range=…` |
| Pending wagers | Today, This week, All pending | `/bets?range=…` |
| Graded wagers | This week, Last 4 weeks, Last 90 days | `/bets?view=settled&range=…` |

**Account activity** lists every posting to the balance (deposits, withdrawals, adjustments,
settled wagers) with its amount and the balance after it, newest first, and the period's net.
Non-wager leaves the wager settlements out. It reads accounts-service
`GET /api/transactions/by-customer/{id}?from=&excludeWagers=`, which a customer may read only for
itself. Weeks start on Monday and periods at local midnight; Last 4 weeks is this week and the
three before it.

The
figures come from **accounts-service** itself (`GET /api/customers/{id}`, which a customer may
read only for itself), through the `/accounts-api` prefix:

| Host | Route |
|------|-------|
| vite dev server | `/accounts-api/*` → `http://localhost:5020/api/*` (`vite.config.ts`) |
| demo (nginx) | `/accounts-api/*` → `accounts-service:8080/api/*` (`demo/nginx/betting-ui.conf`) |
| AWS (CloudFront) | `/accounts-api/*` → rewritten to `/api/*`, ALB → accounts-service (`terraform/modules/s3-frontend`) |

Any other host serving betting-ui must route `/accounts-api/*` the same way, beside `/api`.

All routes except `/login` require a valid JWT. Unauthenticated requests redirect to `/login`.

Staff (Employee) logins are shown what the permissions auth-service gives their role allow
(`src/lib/access.ts`, mirroring betting-service): a LinesMaker sets lines and shades but does not
set up or grade games; Supervisor, ReadOnly, AgentManager review any agent's pending wagers; a
TicketWriter posts wagers for any player. The login's `userType` and `permissions` are kept in
the auth store; an agent login's domain id is kept as its agent id, and a customer (player)
login's as its customer id.

A player bets for itself: the wager form has no customer field (agents, Admin and ticket writers
still name the customer), and its teaser list is `GET /teasers`, which answers with the teasers
offered to that player. betting-service still checks the account on every quote and wager.

The game detail's line editors check what betting-service accepts (`src/lib/lineRules.ts`):
American prices of +100 and above or -100 and below, spreads and totals in half points. A refused
line shows its reason under the editor.

---

## Getting Started

### Prerequisites
- Node.js 20+
- npm 10+
- `auth-service`, `betting-service` and (for a player's balance) `accounts-service` running locally (or point `VITE_API_BASE_URL` at a remote environment)

### Install & run
```bash
npm install
npm run dev
# App available at http://localhost:5173
```

---

## Environment Variables

Create a `.env.local` file (never commit this file):

```env
VITE_API_BASE_URL=http://localhost:5001
VITE_ALERTS_HUB_URL=http://localhost:5004/hubs/alerts
```

| Variable | Default | Description |
|---|---|---|
| `VITE_API_BASE_URL` | `http://localhost:5001` | Base URL for all API calls (auth + betting services behind ALB in production) |
| `VITE_ALERTS_HUB_URL` | `http://localhost:5004/hubs/alerts` | SignalR hub URL for live odds updates |

In production these are baked into the static bundle at build time via the CI pipeline.

---

## Available Scripts

| Script | Description |
|---|---|
| `npm run dev` | Start Vite dev server with HMR |
| `npm run build` | Type-check + production bundle to `dist/` |
| `npm run preview` | Serve the production build locally |
| `npm test` | Run Vitest unit tests (single run) |
| `npm run test:watch` | Run Vitest in watch mode |
| `npm run test:coverage` | Unit tests with coverage report |
| `npm run test:e2e` | Run Playwright E2E tests |
| `npm run lint` | ESLint (zero warnings policy) |
| `npm run type-check` | TypeScript type check without emitting |

---

## Testing

### Unit tests (Vitest)
```bash
npm test
```

Tests live in `src/test/` (271 tests across 20 files). They use `jsdom` for the DOM. Page tests mock `bettingApi`, and `src/test/pageHelpers.tsx` renders a page at a route with its own query client. `bettingApi.test.ts` runs the real axios client against a fake transport. That covers every endpoint's method, URL and parameters, and the token refresh:
- requests that fail with 401 together share one refresh;
- the user is signed out when there is no refresh token, when the refresh is refused, or when the retried request is refused again.

`npm run test:coverage` fails below **90%** for lines, statements, functions and branches (`vite.config.ts`), and CI runs it. Currently: about 99% lines, 97% branches and 99% functions. `src/main.tsx` and `src/types/` are excluded.

### E2E tests (Playwright)
```bash
# Playwright starts the dev server automatically via webServer config
npm run test:e2e
```

E2E spec: `e2e/betting-flow.spec.ts` (16 tests across 4 describe blocks):
- **Login page** — form elements, empty validation, bad credentials, unauthenticated redirect
- **Betting flow — happy path** — sport selection, game selection, wager entry, confirmation, place-another loop
- **Wager entry — validation** — no bet type, below minimum, above maximum
- **Pending wagers** — list view, cancel flow

#### Running against a specific environment
```bash
BETTING_UI_URL=https://staging.cog.example.com npx playwright test
```

---

## Project Structure

```
src/
├── api/
│   ├── client.ts          # Axios instance (JWT interceptor, 401 → refresh)
│   ├── bettingApi.ts      # Wager + game API functions
│   └── authApi.ts         # Login / refresh API functions
├── components/
│   ├── Layout.tsx          # App shell (nav, auth guard)
│   ├── SportCard.tsx
│   ├── GameRow.tsx
│   └── WagerForm.tsx
├── pages/
│   ├── LoginPage.tsx
│   ├── SportsPage.tsx
│   ├── GamesPage.tsx
│   ├── WagerPage.tsx
│   ├── ConfirmationPage.tsx
│   └── PendingWagersPage.tsx
├── stores/
│   └── authStore.ts        # Zustand store (access token, user info)
├── types/
│   └── betting.ts          # TypeScript interfaces
└── test/
    └── setup.ts            # Vitest global setup
```

---

## Production Build

```bash
npm run build
# Output: dist/
```

The `dist/` folder is deployed to S3 + CloudFront via Terraform (see `terraform/modules/s3-frontend`). All routes fall back to `index.html` via a CloudFront custom error response (SPA routing).

---

## Key Design Decisions

- **TanStack Query** — all server state (games, lines, wager results) is managed via `useQuery` / `useMutation`. No Redux.
- **Zustand** — auth token and user info only. Persisted to `sessionStorage` so a page refresh keeps the user logged in.
- **Axios interceptor** — transparently refreshes the access token on 401 responses and retries the original request.
- **`data-testid` attributes** — all interactive elements used in E2E tests carry `data-testid` (e.g., `sport-card`, `game-row`, `bet-type-spread`, `win-amount`). Do not remove these.
- **Strict TypeScript** — `"strict": true` in `tsconfig.json`. No `any` types.
- **Real-time odds** — `@microsoft/signalr` connects to `alerts-service` hub on mount. Odds updates invalidate the relevant TanStack Query cache entry automatically.
