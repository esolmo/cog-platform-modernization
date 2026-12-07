# lottery-ui

Pick3 and Pick4 lottery ticket purchasing single-page application. Replaces the `Lottery` ASP.NET WebForms application.

**Dev server:** `http://localhost:5176`  
**Tech:** React 18, TypeScript (strict), Vite, TanStack Query v5, Zustand, React Hook Form, Zod, Tailwind CSS

---

## Pages

| Route | Page | Description |
|---|---|---|
| `/login` | LoginPage | Logs in at auth-service (`/api/auth/login`); tokens are kept in sessionStorage (`src/stores/authStore.ts`) and refreshed once on a 401. Every other page requires a login |
| `/games` | GamesPage | Pick3 / Pick4 game selection |
| `/pick/:drawingId` | PickPage | Number selection + pick type (straight/boxed) + amount |
| `/history` | HistoryPage | Customer's past tickets, each with its status: Pending, Won $x or No win |
| `/results` | ResultsPage | Admin, LotteryManager and staff with Lottery.Manage (e.g. SuperAdmin) only: drawings held recently, posting a result (confirmed before it is sent, since winners are paid at once) and grading again. An Admin can correct a posted result (new digits and a reason); every drawing lists its corrections |
| `/prizes` | PrizesPage | Admin, LotteryManager and staff with Lottery.Manage only: each game's straight and boxed prize multipliers (1-10000, at most 2 decimals) and who changed them last. The games list and the pick page show customers what a game pays; sold tickets keep the prize they were bought with |
| `/tickets/:id` | TicketDetailPage | Ticket detail: picks, status, payout and the drawing's winning numbers; the winning pick is highlighted |

**Play date:** each drawing is one dated draw, and lottery-service lists only those still on sale.
PickPage sets the play date (UTC) to the selected drawing's own day (`src/lib/playDate.ts`) and shows drawing times
in UTC. A failed purchase shows lottery-service's reason; when the drawing has closed meanwhile (`SALES_CLOSED`,
`DRAWING_EXPIRED`, `DRAWING_NOT_FOUND`) the drawing list is reloaded (`src/lib/purchaseError.ts`).

**Ticket outcome:** `src/lib/ticketOutcome.ts` labels the status, formats picks by the ticket's `gameType` (a Pick 4
pick ending in 0 keeps four numbers) and marks a pick winning when its numbers equal the drawn digits in order.
Results are posted by a LotteryManager on `/results`.

---

## Getting Started

```bash
npm install
npm run dev
# http://localhost:5176
```

### Prerequisites
- `auth-service` on port 5001
- `lottery-service` on port 5006

---

## Environment Variables

`.env.local`:
```env
VITE_API_BASE_URL=http://localhost:5001
VITE_LOTTERY_SERVICE_URL=http://localhost:5006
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

## Production Build

```bash
npm run build
# dist/ deployed to S3 + CloudFront
```
