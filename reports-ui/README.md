# reports-ui

Reporting dashboard single-page application for the COG platform. Displays wager activity, transaction, and agent performance reports with sortable tables and charts. Replaces the `WebReports` ASP.NET WebForms application (Telerik RadControls).

**Dev server:** `http://localhost:5177`  
**Tech:** React 18, TypeScript (strict), Vite, TanStack Query v5, TanStack Table v8, Recharts, Tailwind CSS

---

## Pages

| Route | Page | Description |
|---|---|---|
| `/login` | LoginPage | Signs in through auth-service; logins without `Reports.View`/`Reports.Export` are turned away |
| `/wagers` | WagersReport | Wager activity of a login (at most 20 characters) over a date range (an agent: its own login) |
| `/transactions` | TransactionsReport | Changed transactions of an agent hierarchy or a customer |
| `/agents` | AgentsReport | Agents and customers in an agent hierarchy, by a search of at most 10 characters |

Every page but `/login` needs a current token (kept in `localStorage.accessToken`); a 401 signs
the user out. For an agent the forms start from its own agent id and login: reports-service
limits agents to their own hierarchy (see [reports-service](../reports-service/README.md)).

---

## Getting Started

```bash
npm install
npm run dev
# http://localhost:5177
```

### Prerequisites
- `auth-service` on port 5010 (the dev server proxies `/api/auth` to it)
- `reports-service` on port 5070 (`/api`)

---

## Environment Variables

`.env.local`:
```env
VITE_API_BASE_URL=http://localhost:5001
VITE_REPORTS_SERVICE_URL=http://localhost:5007
```

---

## Available Scripts

| Script | Description |
|---|---|
| `npm run dev` | Start dev server |
| `npm run build` | Production build |
| `npm test` | Vitest unit tests |
| `npm run test:coverage` | Tests with coverage; fails below 90% (lines, statements, functions, branches). CI runs this |
| `npm run lint` | ESLint |

---

## Key Libraries

| Library | Use |
|---|---|
| TanStack Table v8 | Sortable, paginated data tables with column filtering |
| Recharts | Bar/line charts for volume trends |
| date-fns | Date range picker formatting |

---

## Production Build

```bash
npm run build
# dist/ deployed to S3 + CloudFront
```
