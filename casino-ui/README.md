# casino-ui

Live Dealer casino single-page application for the COG platform. Provides customers with a balance dashboard, chip transfer (deposit/withdraw), and a lobby link that launches the external Live Dealer provider. Replaces the `Cog-web-betting/crazyhorse/` Classic ASP pages.

**Dev server:** `http://localhost:5178`  
**Tech:** React 18, TypeScript (strict), Vite, TanStack Query v5, Zustand, React Hook Form, Zod, Tailwind CSS

---

## Pages & Flow

```
/login          ← JWT auth (posts to auth-service)
/setup          ← Nickname registration (first visit only)
/casino         ← Lobby: balance cards + transfer modal + Play Now link
```

- `/casino` redirects to `/setup` when the casino session returns 404 (player not registered yet).
- All routes except `/login` require a valid JWT.

---

## Getting Started

### Prerequisites
- Node.js 20+
- npm 10+
- `auth-service` running on port 5010
- `casino-service` running on port 5080

### Install & run
```bash
npm install
npm run dev
# App available at http://localhost:5178
```

---

## Environment Variables

Create a `.env.local` file if you need to override the default Vite proxy targets:

```env
# No required env vars for local dev — proxy in vite.config.ts handles routing.
# For production builds, API requests go to the same origin (served behind a reverse proxy).
```

---

## Available Scripts

| Script | Description |
|---|---|
| `npm run dev` | Start Vite dev server on port 5178 |
| `npm run build` | Type-check + production bundle to `dist/` |
| `npm run preview` | Serve production build locally |
| `npm test` | Run Vitest unit tests |
| `npm run test:watch` | Vitest in watch mode |
| `npm run test:coverage` | Unit tests with coverage; fails below 90% (lines, statements, functions, branches). CI runs this |
| `npm run lint` | ESLint (zero warnings policy) |
| `npm run type-check` | TypeScript type check |

---

## Testing

```bash
npm test                # 52 tests
npm run test:coverage   # what CI runs: fails below 90%
```

The tests cover the happy path and the edge cases and failures:
- **CasinoLobbyPage:**
  - balances and playthrough;
  - an unregistered player is sent to `/setup` without a retry;
  - any other session failure is retried twice, then reported;
  - deposits and withdrawals; amounts that are empty, zero or negative are refused;
  - a declined transfer, with or without a reason;
  - a transfer still in flight (202 from casino-service): the dialog closes and an amber notice with the service's message stays until dismissed, so the transfer is not retried;
  - service, ProblemDetails and network errors;
  - pending state; closing the dialog.
- **LoginPage and SetupPage:** the service's reason or a generic message; a missing customer id; trimmed nicknames; pending state.
- **`casinoApi.test.ts`:** the client through a fake transport, covering the bearer token and every endpoint's method, URL and body, and a 202 transfer read as pending.
- **`appRoutes.test.tsx`:** anonymous redirects, `/` and unknown paths, the layout's active link and sign-out.

---

## Project Structure

```
src/
├── api/
│   └── casinoApi.ts       # Axios instance (bearer token) + session, balance, register, transfer calls
├── lib/
│   └── apiError.ts        # The service's reason for a refusal ({ error } or ProblemDetails title)
├── pages/
│   ├── LoginPage.tsx
│   ├── SetupPage.tsx      # Nickname registration
│   ├── CasinoLobbyPage.tsx
│   └── __tests__/
├── stores/
│   └── authStore.ts       # Zustand (accessToken, loginName, customerId), in sessionStorage
├── App.tsx                # Routes + RequireAuth guard
├── main.tsx               # Entry point (QueryClientProvider + BrowserRouter)
└── test/                  # setup, api client, routes, token storage
```

---

## Vite Proxy (local dev)

| Path prefix | Target | Purpose |
|---|---|---|
| `/api` | `http://localhost:5080` | casino-service (balance, session, transfer) |

Auth calls (`/api/auth/login`) are also proxied to port 5080, which forwards to auth-service internally — or override by splitting the proxy if auth-service is run standalone.

---

## Production Build

```bash
npm run build
# Output: dist/ → deployed to S3 + CloudFront via Terraform
```

---

## Key Design Decisions

- **Redirect-to-setup on 404** — `CasinoLobbyPage` catches a 404 on the session query and navigates to `/setup` rather than showing an error, giving new players a smooth onboarding path.
- **60-second balance poll** — TanStack Query `refetchInterval: 60_000` keeps balances reasonably fresh without hammering the backend.
- **Play Now link** — opens `session.lobbyUrl` in a new tab (`target="_blank" rel="noopener noreferrer"`); the URL is provided by casino-service and contains a short-lived token issued by the Live Dealer provider.
- **Zustand auth store** — persists `accessToken`, `loginName`, and `customerId` in memory only (no localStorage); session is lost on page refresh, forcing re-login for security.
