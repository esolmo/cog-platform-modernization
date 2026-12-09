import { test, expect, Page } from '@playwright/test'

// ── Helpers ────────────────────────────────────────────────────────────────────
//
// Staff and agents pick prices on the board (picking stays on it), then open the
// sidebar's Wager Slip, where they name the customer. A player (customer login)
// gets the sportsbook layout: the slip is beside the board and has no customer.

async function loginAs(page: Page, username = 'agent1', password = 'P@ssw0rd!') {
  await page.goto('/login')
  await page.getByLabel('Username').fill(username)
  await page.getByLabel('Password').fill(password)
  await page.getByRole('button', { name: 'Sign in' }).click()
  await expect(page).not.toHaveURL('/login', { timeout: 5000 })
}

/** The board's first price: a spread, total or moneyline button in a game row. */
function firstPrice(page: Page) {
  return page.getByTestId('game-row').getByRole('button', { pressed: false }).first()
}

/** Staff: opens the first sport, picks its first price, and opens the wager slip page. */
async function pickFirstPriceAndOpenSlip(page: Page) {
  await page.goto('/sports')
  await page.getByTestId('sport-card').first().click()
  await firstPrice(page).click()
  await page.getByRole('link', { name: 'Wager Slip (1)' }).click()
  await expect(page).toHaveURL('/wager/new')
}

// ── Login page ─────────────────────────────────────────────────────────────────

test.describe('Login page', () => {
  test('renders all form elements', async ({ page }) => {
    await page.goto('/login')
    await expect(page.getByRole('heading', { name: 'COG Betting' })).toBeVisible()
    await expect(page.getByLabel('Username')).toBeVisible()
    await expect(page.getByLabel('Password')).toBeVisible()
    await expect(page.getByRole('button', { name: 'Sign in' })).toBeVisible()
  })

  test('validates empty submission', async ({ page }) => {
    await page.goto('/login')
    await page.getByRole('button', { name: 'Sign in' }).click()
    await expect(page.getByText('Username is required')).toBeVisible()
    await expect(page.getByText('Password is required')).toBeVisible()
  })

  test('shows error for bad credentials', async ({ page }) => {
    await page.goto('/login')
    await page.getByLabel('Username').fill('nobody')
    await page.getByLabel('Password').fill('wrongpass')
    await page.getByRole('button', { name: 'Sign in' }).click()
    await expect(page.getByText(/invalid credentials/i)).toBeVisible({ timeout: 5000 })
  })

  test('redirects unauthenticated user to login', async ({ page }) => {
    await page.goto('/sports')
    await expect(page).toHaveURL('/login')
  })
})

// ── Full betting flow: Login → Sport → Game/Line → Wager → Confirmation ───────

test.describe('Betting flow — happy path', () => {
  test.beforeEach(async ({ page }) => {
    await loginAs(page)
  })

  test('lands on sport selection after login', async ({ page }) => {
    await expect(page).toHaveURL('/sports')
    await expect(page.getByRole('heading', { name: 'Select Sport' })).toBeVisible()
  })

  test('sport cards are listed', async ({ page }) => {
    await page.goto('/sports')
    const sportCards = page.getByTestId('sport-card')
    await expect(sportCards.first()).toBeVisible()
  })

  test('selecting a sport shows its games on the board', async ({ page }) => {
    await page.goto('/sports')
    await page.getByTestId('sport-card').first().click()
    await expect(page).toHaveURL(/\/sports\/\d+\/games/)
    await expect(page.getByTestId('game-row').first()).toBeVisible()
  })

  test('picking a price keeps it lit on the board and puts it on the wager slip', async ({ page }) => {
    await page.goto('/sports')
    await page.getByTestId('sport-card').first().click()
    const price = firstPrice(page)
    const label = (await price.getAttribute('aria-label')) ?? ''
    await price.click()

    await expect(page).toHaveURL(/\/sports\/\d+\/games/)
    await expect(page.getByTestId('game-row').getByRole('button', { name: label, exact: true })).toHaveAttribute('aria-pressed', 'true')
    await page.getByRole('link', { name: 'Wager Slip (1)' }).click()
    await expect(page).toHaveURL('/wager/new')
    await expect(page.getByRole('heading', { name: 'Create Wager' })).toBeVisible()
    await expect(page.getByText('Selected Plays')).toBeVisible()
    await expect(page.getByLabel('Customer (login or ID)')).toBeVisible()
  })

  test('submitting a valid wager reaches the confirmation step and posts it', async ({ page }) => {
    await pickFirstPriceAndOpenSlip(page)

    await page.getByLabel('Customer (login or ID)').fill(String(process.env['E2E_CUSTOMER_ID'] ?? '1'))
    await page.getByLabel('Risk Amount ($)').fill('110')
    await page.getByRole('button', { name: 'Review Wager' }).click()

    await expect(page).toHaveURL('/wager/confirm')
    await expect(page.getByRole('heading', { name: 'Confirm Wager' })).toBeVisible()
    await expect(page.getByText('$110.00')).toBeVisible()

    await page.getByRole('button', { name: 'Submit Wager' }).click()

    await expect(page).toHaveURL('/wagers/pending', { timeout: 5000 })
    await expect(page.getByRole('heading', { name: 'Pending Wagers' })).toBeVisible()
    await expect(page.locator('table tbody tr').first()).toBeVisible()
  })

  test('Back button on confirmation returns to wager entry', async ({ page }) => {
    await pickFirstPriceAndOpenSlip(page)
    await page.getByLabel('Customer (login or ID)').fill(String(process.env['E2E_CUSTOMER_ID'] ?? '1'))
    await page.getByLabel('Risk Amount ($)').fill('110')
    await page.getByRole('button', { name: 'Review Wager' }).click()
    await expect(page).toHaveURL('/wager/confirm')

    await page.getByRole('button', { name: 'Back' }).click()
    await expect(page).toHaveURL('/wager/new')
  })
})

// ── Wager entry — validation ──────────────────────────────────────────────────

test.describe('Wager entry — validation', () => {
  test.beforeEach(async ({ page }) => {
    await loginAs(page)
  })

  test('navigating directly with no games selected shows an empty-state message', async ({ page }) => {
    await page.goto('/wager/new')
    await expect(page.getByText(/no games selected/i)).toBeVisible()
  })

  test('submit with no customer shows validation error', async ({ page }) => {
    await pickFirstPriceAndOpenSlip(page)
    await page.getByLabel('Risk Amount ($)').fill('110')
    await page.getByRole('button', { name: 'Review Wager' }).click()
    await expect(page.getByText('Enter the customer login or ID')).toBeVisible()
  })

  test('submit with risk above maximum shows error', async ({ page }) => {
    await pickFirstPriceAndOpenSlip(page)
    await page.getByLabel('Customer (login or ID)').fill(String(process.env['E2E_CUSTOMER_ID'] ?? '1'))
    await page.getByLabel('Risk Amount ($)').fill('999999')
    await page.getByRole('button', { name: 'Review Wager' }).click()
    await expect(page.getByText(/exceeds maximum/i)).toBeVisible()
  })
})

// ── Pending wagers ─────────────────────────────────────────────────────────────

test.describe('Pending wagers', () => {
  test.beforeEach(async ({ page }) => {
    await loginAs(page)
  })

  test('pending wagers page shows list', async ({ page }) => {
    await page.goto('/wagers/pending')
    await expect(page.getByRole('heading', { name: /pending wagers/i })).toBeVisible()
  })
})

// ── A player bets for itself ──────────────────────────────────────────────────

test.describe('Player sportsbook', () => {
  test.beforeEach(async ({ page }) => {
    await loginAs(page, 'seedcust1')
  })

  test('opens the first sport on the board, with the sports as tabs and an empty slip', async ({ page }) => {
    await expect(page).toHaveURL(/\/sports\/\d+\/games/)
    await expect(page.getByRole('navigation', { name: 'Sports' })).toBeVisible()
    await expect(page.getByRole('region', { name: 'Bet slip' })).toContainText('Pick a price on the board')
  })

  test('bets a price from the slip, without naming a customer, and comes back to the board', async ({ page }) => {
    await firstPrice(page).click()

    const slip = page.getByRole('region', { name: 'Bet slip' })
    await expect(slip.getByLabel('Customer (login or ID)')).toHaveCount(0)
    await slip.getByLabel('Risk Amount ($)').fill('10')
    await slip.getByRole('button', { name: 'Review Bet' }).click()

    await expect(page).toHaveURL('/wager/confirm')
    await expect(page.getByRole('heading', { name: 'Confirm Bet' })).toBeVisible()
    await page.getByRole('button', { name: 'Place Bet' }).click()

    await expect(page).toHaveURL(/\/sports\/\d+\/games/, { timeout: 5000 })
    await expect(page.getByRole('status')).toContainText(/Bet #\d+ placed\./)
    await expect(page.getByRole('region', { name: 'Bet slip' })).toContainText('Pick a price on the board')

    // The banner leads to My Bets, where the bet is open.
    const placed = (await page.getByRole('status').textContent())?.match(/Bet #(\d+)/)?.[1]
    await page.getByRole('link', { name: 'See your open bets' }).click()
    await expect(page).toHaveURL('/bets')
    await expect(page.getByRole('article', { name: `Bet #${placed}` })).toContainText('Open')
  })

  test('shows its balance in the top bar and its account, read from accounts-service', async ({ page }) => {
    await expect(page.getByTestId('summary-available')).toHaveText(/^\$[\d,]+\.\d\d$/)

    await page.getByRole('link', { name: 'Account', exact: true }).click()
    await expect(page).toHaveURL('/account')
    await expect(page.getByTestId('account-credit')).toHaveText(/^\$[\d,]+\.\d\d$/)
    await expect(page.getByTestId('account-wager-limit')).toHaveText(/^\$[\d,]+\.\d\d$/)
    await expect(page.getByTestId('account-week')).toHaveText(/\$[\d,]+\.\d\d$/)
  })

  test('opens the reports from the account page: activity read from accounts-service, bets by period', async ({ page }) => {
    await page.getByRole('link', { name: 'Account', exact: true }).click()
    await page.getByRole('link', { name: 'All activity: Last 90 days' }).click()
    await expect(page).toHaveURL(/\/account\/activity\?range=90d$/)
    await expect(page.getByTestId('activity-summary').or(page.getByText('No activity in this period.'))).toBeVisible()

    await page.getByRole('tab', { name: 'Non-wager' }).click()
    await expect(page).toHaveURL(/kind=non-wager/)
    await expect(page.getByTestId('activity-summary').or(page.getByText('No deposits, withdrawals or adjustments in this period.'))).toBeVisible()

    await page.getByRole('link', { name: '← Account' }).click()
    await page.getByRole('link', { name: 'Graded wagers: Last 4 weeks' }).click()
    await expect(page.getByRole('table', { name: 'Weekly figures' }).getByRole('row')).toHaveCount(6)
  })

  test('shows the settled bets a week at a time', async ({ page }) => {
    await page.getByRole('link', { name: 'My Bets' }).click()
    await page.getByRole('tab', { name: 'Settled' }).click()

    await expect(page.getByTestId('week-label')).toContainText('This week')
    await expect(page.getByRole('table', { name: 'Daily figures' }).getByRole('row')).toHaveCount(9)
    await page.getByRole('button', { name: '← Previous week' }).click()
    await expect(page.getByTestId('week-label')).toContainText('Last week')
  })
})
