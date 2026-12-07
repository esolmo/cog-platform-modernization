# @cog/ui-components

Shared React components for the COG UIs (Tailwind classes, dark theme): `Alert`, `Badge`,
`Button`, `DataTable`, `FormField`, `Input`, `LoadingSpinner`, `Modal`, `NavBar`, `PageHeader`
and the `cn` class-merging helper. Everything is exported from `src/index.ts`.

```tsx
import { Button, Modal } from '@cog/ui-components'
```

## Scripts

```bash
npm ci
npm run type-check      # tsc --noEmit
npm test                # vitest
npm run test:coverage   # vitest with coverage; fails below 90% lines/branches/functions/statements
npm run build           # tsc → dist/
```

CI (`.github/workflows/frontend-apps.yml`, job `test-ui-components`) runs the type check and
`test:coverage` whenever `shared/ui-components/` changes.

## Tests

`tests/` holds one suite per component. Each covers its default props and every variant, as well as the
edge cases:
- `DataTable`: empty, loading and null cells;
- `Modal`: a click inside it doesn't close it, keys other than Escape are ignored, and it stops listening once closed;
- `FormField`: an error replaces the hint;
- `Button`: no click while loading;
- `Button` and `Input`: refs are forwarded.
