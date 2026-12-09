# accounts-ui

Customer account management single-page application for the COG platform. Provides agents with a full customer dashboard: personal info, credit limits, transaction history, and new transaction entry. Replaces the Accounts Delphi desktop (56 forms) and the `Cog-web-betting/Accounts/` ASP pages.

**Dev server:** `http://localhost:5174`  
**Tech:** React 18, TypeScript (strict), Vite, TanStack Query v5, Zustand, React Hook Form, Zod, Tailwind CSS

---

## Pages & Flow

```
/login
  └── /customers                   ← Paginated customer list with status/balance columns
        ├── /customers/new         ← Create new customer form (personal info + limits)
        └── /customers/:id         ← Customer dashboard
              ├── Personal tab     ← Login name, contact info, odds format
              ├── Limits tab       ← Wager limits, credit limit, hard limit
              └── Transactions tab ← Transaction history + new transaction form
/agents                            ← Agent hierarchy tree
/reports/weekly-figures            ← Weekly Figures (legacy agent menu)
/reports/position-by-game          ← Position by Game (legacy Agent Position)
/reports/customer-transactions     ← Customer Transactions (legacy AgTransactions.asp)
/reports/ip-checker                ← IP Checker (legacy AgIpReport.asp)
```

All routes except `/login` require a valid JWT.

### Agent reports

The legacy agent menu's reports (`AgMenu.asp`) are moving here, one page at a time.

**Weekly Figures** (`/reports/weekly-figures`, legacy `AgICCustDailyFigure.asp`):
- one row per player, Monday to Sunday in the user's own time zone, with each day's result (positive: the player won), the week and what the open bets risk;
- players are grouped by agent, with subtotals when there is more than one agent, and grand totals;
- **‹ Previous / Next ›** move a week at a time (`?week=-1`); future weeks are never asked for;
- an agent with sub-agents can narrow it to one of them and the agents under it (`?agent=`);
- clicking a day lists the bets graded that day, with their legs, stake and result (the latest 200; the page says when there are more).

**Position by Game** (`/reports/position-by-game`, legacy `AgICPositionNew.asp`):
- a card per game with open bets, in start order, with each period's markets and both sides (team names, or over/under);
- per side: the straight bets, what they risk and would win, **Agent if wins** (green when the agent comes out ahead, red when it pays), and the parlay, teaser and if-bet legs on it;
- open bets and total at risk on top; **Agent** and **Sport** filters (`?agent=`, `?sport=`); refreshes every minute and on **Refresh**.

**Customer Transactions** (`/reports/customer-transactions`, legacy `AgTransactions.asp`):
- the deposits, withdrawals, free play and adjustments of every player under the agent and its sub-agents, newest first, 50 a page (bets are not listed); credits, debits and net over everything matched;
- the agent menu's header figures on top: current agent, **Week total** (what its players won or lost this week, from Weekly Figures), **Weekly players** (players with a graded bet this week) and **Agent makeup** ("N/A" when none);
- filters in the address: **Agent** (`?agent=`; staff choose one first), **Period** (`?period=` this week, last week, last 30 or 90 days), kinds (`?types=Deposit,Withdrawal`), and a player (`?player=`, by clicking a login; ✕ clears it).

**IP Checker** (`/reports/ip-checker`, legacy `AgIpReport.asp`):
- by default, the addresses two or more of the agent's players signed in from, each with its players, their agent, sign-ins, first and last;
- click a player for every address it used (`?player=`), or an address for its players (`?ip=`); the search box takes a login or an address; **Show shared addresses** goes back;
- **Agent** and **Period** (last 2, 7 or 14 days, 4 weeks; `?days=`) filters; staff choose an agent first;
- the legacy warning stays: a shared address is not proof, since some providers give many customers one address.

The agent filter and names are shared by the report pages (`lib/useAgentNames.ts`, `components/AgentSelect.tsx`).

The figures come from betting-service (`GET /api/agent-reports/weekly-figures`, `GET /api/agent-reports/position`, `GET /api/games/sports`); the bets from `GET /api/wagers`. accounts-ui reaches betting-service through its own prefix:

| Host | Route |
|---|---|
| vite dev server | `/betting-api/*` → `http://localhost:5050/api/*` (`vite.config.ts`) |
| demo (nginx) | `/betting-api/*` → `betting-service:8080/api/*` (`demo/nginx/accounts-ui.conf`) |
| AWS (CloudFront) | `/betting-api/*`, rewritten to `/api/*`, ALB → betting-service (`terraform/environments/*/main.tf`) |

Both clients share one token refresh (`src/api/client.ts`).

### Staff roles

Besides agents (who work within their own hierarchy), staff logins use the app with the
permissions auth-service gives their role; `src/lib/access.ts` mirrors accounts-service's
policies and hides what the server would refuse:

| Role | Sees | Can |
|---|---|---|
| Cashier | every customer (search by login) | post deposits and withdrawals (cash, wire, check, bank transfer), alone or in Batch Transactions |
| AgentManager | customers, agents, settlement, position | everything an Admin can do here |
| Supervisor, ReadOnly | customers, agents, settlement, position | nothing: forms are read-only |
| TicketWriter | customers | nothing (looks players up while taking calls) |

The login response's `userType` and `permissions` are kept in the auth store for this.

---

## Getting Started

### Prerequisites
- Node.js 20+
- npm 10+
- `auth-service` and `accounts-service` running locally

### Install & run
```bash
npm install
npm run dev
# App available at http://localhost:5174
```

---

## Environment Variables

Create a `.env.local` file:

```env
VITE_API_BASE_URL=http://localhost:5001
```

| Variable | Default | Description |
|---|---|---|
| `VITE_API_BASE_URL` | `http://localhost:5001` | Base URL for all API requests (auth + accounts services) |

---

## Available Scripts

| Script | Description |
|---|---|
| `npm run dev` | Start Vite dev server |
| `npm run build` | Type-check + production bundle to `dist/` |
| `npm run preview` | Serve production build locally |
| `npm test` | Run Vitest unit tests |
| `npm run test:watch` | Vitest in watch mode |
| `npm run test:coverage` | Unit tests with coverage report |
| `npm run test:e2e` | Run Playwright E2E tests |
| `npm run lint` | ESLint (zero warnings policy) |
| `npm run type-check` | TypeScript type check |

---

## Testing

### Unit tests (Vitest)
```bash
npm test
npm run test:coverage   # what CI runs: fails below 90% lines, statements, functions or branches
```

265 tests in 13 files under `src/test/`, covering every page and tab, the API layer and the
access rules. They test the failure paths as well as the happy path: refused saves (403, 409,
`ProblemDetails` titles, `{ error }` bodies), failed loads, a 404 shown apart from a 500, form
validation, empty lists, paging, and what each role may see and post.

- `helpers.tsx`: `renderAt` (router, fresh query client, a probe of the current location),
  `signIn` for an agent or staff login, `httpError`, `paged`, `makeCustomer`, `makeAgent`.
- Page tests mock `src/api/accountsApi`. `accountsApi.test.ts` drives the real axios client
  against a fake adapter, to test URLs, encoding and the single-flight token refresh.
- Run coverage from a path with an upper-case drive letter (`F:\...` in PowerShell). Under
  Git Bash the lower-case `/f/` path makes v8 report every file twice, once at 0%.

### E2E tests (Playwright)
```bash
npm run test:e2e
```

Playwright config: `playwright.config.ts` (base URL `http://localhost:5174`, Chromium only).

E2E spec: `e2e/accounts-flow.spec.ts` (16 tests across 5 describe blocks):
- **Login page** — form elements, empty validation, bad credentials, unauthenticated redirect
- **Customer list** — lands on `/customers` after login, table rows, New Customer nav, View link
- **Customer dashboard** — status badge, balance cards, tab navigation
- **Transaction creation** — zero-amount validation, credit/debit posting, history table
- **Create new customer** — section rendering, login name validation, cancel, full create flow

#### Running against a specific environment
```bash
ACCOUNTS_UI_URL=https://staging.cog.example.com npx playwright test
```

---

## Project Structure

```
src/
├── api/
│   ├── client.ts            # Axios instance (JWT interceptor, 401 → refresh)
│   └── accountsApi.ts       # Customer, transaction, agent API functions
├── components/
│   └── Layout.tsx            # App shell + auth guard
├── pages/
│   ├── LoginPage.tsx
│   ├── CustomerListPage.tsx
│   ├── CustomerDashboardPage.tsx
│   ├── CreateCustomerPage.tsx
│   ├── AgentHierarchyPage.tsx
│   └── customer-tabs/
│       ├── PersonalTab.tsx
│       ├── LimitsTab.tsx
│       └── TransactionsTab.tsx
├── stores/
│   └── authStore.ts          # Zustand (access token, agentId, loginName)
└── types/
    └── accounts.ts           # TypeScript interfaces
```

---

## Production Build

```bash
npm run build
# Output: dist/  → deployed to S3 + CloudFront
```

---

## Key Design Decisions

- **TanStack Query** — customer list, dashboard data, and transaction history are all server state. The `transactions` query is only enabled when the Transactions tab is active (lazy loading).
- **Optimistic balance update** — after `POST /api/transactions` succeeds, TanStack Query invalidates both the `['transactions', customerId]` and `['customer', customerId]` cache keys so the balance cards and history table refresh automatically.
- **Zod validation** — form validation schemas mirror the API request contracts; errors surface immediately client-side before a network call is made. Agent and customer login names share `lib/loginName.ts` (3-10 letters, digits, `.`, `_`, `-`), the rule accounts-service enforces.
- **`data-testid` attributes** — interactive elements used in E2E tests carry `data-testid`. Do not remove these.
