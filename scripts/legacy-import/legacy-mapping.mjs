// =============================================================================
// How rows of the legacy COGDB (2014 web site and Delphi clients) become requests
// to the modern services. Pure functions: scripts/legacy-import/import-legacy.mjs
// reads the rows and sends the requests; legacy-mapping.test.mjs tests the rules.
// =============================================================================

/** Legacy Agent.AgentType (M, A, S) as accounts-service's AgentType and auth-service's role. */
const AGENT_TYPES = {
  M: { agentType: 'Master', role: 'MasterAgent' },
  A: { agentType: 'Agent', role: 'Agent' },
  S: { agentType: 'SubAgent', role: 'SubAgent' },
}

/** Credit and wager ceilings for an agent whose legacy row sets none (ManageCreditLimitMax 0). */
export const DEFAULT_AGENT_LIMITS = {
  Master: { creditLimitMax: 250_000, wagerLimitMax: 25_000 },
  Agent: { creditLimitMax: 100_000, wagerLimitMax: 10_000 },
  SubAgent: { creditLimitMax: 100_000, wagerLimitMax: 10_000 },
}

export function agentKind(legacyType) {
  const kind = AGENT_TYPES[String(legacyType ?? '').trim().toUpperCase()]
  if (!kind) throw new Error(`unknown legacy agent type '${legacyType}'`)
  return kind
}

/** A person's name from CustomerInfo, or the login when the row has none. */
export function displayName(row) {
  const name = [row.nameFirst, row.nameLast].map((part) => String(part ?? '').trim()).filter(Boolean).join(' ')
  return name || row.loginName
}

/**
 * The legacy agents in the order they can be created: every agent after its master.
 * Agents whose master is missing from the rows are put first, as top-level agents.
 */
export function orderAgents(agents) {
  const byId = new Map(agents.map((a) => [a.id, a]))
  const ordered = []
  const placed = new Set()
  const visit = (agent, path = new Set()) => {
    if (placed.has(agent.id)) return
    if (path.has(agent.id)) throw new Error(`legacy agents ${[...path].join(' > ')} form a loop`)
    const master = agent.masterId === null || agent.masterId === undefined ? undefined : byId.get(agent.masterId)
    if (master && master.id !== agent.id) visit(master, new Set([...path, agent.id]))
    placed.add(agent.id)
    ordered.push(agent)
  }
  for (const agent of agents) visit(agent)
  return ordered
}

/** The request that creates the agent in accounts-service. */
export function agentRequest(agent, parentId, createdBy) {
  const { agentType } = agentKind(agent.agentType)
  const defaults = DEFAULT_AGENT_LIMITS[agentType]
  const creditLimitMax = agent.creditLimitMax > 0 ? agent.creditLimitMax : defaults.creditLimitMax
  const wagerLimitMax = agent.wagerLimitMax > 0 ? agent.wagerLimitMax : defaults.wagerLimitMax
  return {
    loginName: agent.loginName,
    name: displayName(agent),
    agentType,
    parentAgentId: parentId ?? null,
    creditLimitMax,
    wagerLimitMax,
    createdBy,
  }
}

/** Legacy money columns on Customer and CustomerBalance are in cents. */
export const dollars = (cents) => Math.round(Number(cents ?? 0)) / 100

/**
 * A player's limits in dollars. Straight bets: the player's own wager limit, else the most its
 * max-wager profile lets the internet bet on a side, money line or total.
 */
export function playerLimits(player) {
  const creditLimit = dollars(player.creditLimitCents)
  const ownWagerLimit = dollars(player.wagerLimitCents)
  const wagerLimit = ownWagerLimit > 0 ? ownWagerLimit : Number(player.profileMaxInternetWager ?? 0)
  return {
    creditLimit,
    hardCreditLimit: creditLimit,
    wagerLimit,
    maxStraightWager: wagerLimit,
    maxParlayWager: dollars(player.parlayMaxBetCents),
    maxParlayPayout: dollars(player.parlayMaxPayoutCents),
    maxTeaserWager: dollars(player.teaserMaxBetCents),
    maxIfBetWager: wagerLimit,
    maxParlayLegs: Number(player.maxParlayLegs ?? 0),
  }
}

/** The request that creates the player in accounts-service. */
export function playerRequest(player, agentId, createdBy, emailDomain = 'legacy.cog.local') {
  const limits = playerLimits(player)
  return {
    loginName: player.loginName,
    agentId,
    email: `${player.loginName.toLowerCase()}@${emailDomain}`,
    creditLimit: limits.creditLimit,
    hardCreditLimit: limits.hardCreditLimit,
    wagerLimit: limits.wagerLimit,
    maxStraightWager: limits.maxStraightWager,
    maxParlayWager: limits.maxParlayWager,
    maxParlayPayout: limits.maxParlayPayout,
    maxTeaserWager: limits.maxTeaserWager,
    maxIfBetWager: limits.maxIfBetWager,
    createdBy,
  }
}

// ─── Sports ──────────────────────────────────────────────────────────────────

/**
 * Legacy tbGame.SportType / SportSubType as a betting-service sport code
 * (database/seed/06_betting_sport_types.sql), or null when it has none.
 */
export function sportCode(sportType, sportSubType) {
  const type = String(sportType ?? '').trim().toLowerCase()
  const sub = String(sportSubType ?? '').trim().toUpperCase()
  const college = /NCAA|COLLEGE|CFB|CBB/.test(sub)
  switch (type) {
    case 'football':
      return college ? 'NCAAF' : 'NFL'
    case 'basketball':
      return college ? 'NCAAB' : 'NBA'
    case 'baseball':
      return 'MLB'
    case 'hockey':
      return 'NHL'
    case 'soccer':
      return 'SOC'
    case 'fighting':
    case 'boxing':
    case 'mma':
      return 'FIGHT'
    case 'tennis':
      return 'TEN'
    case 'golf':
      return 'GOLF'
    default:
      return null
  }
}

// ─── Games and lines ─────────────────────────────────────────────────────────

/**
 * A legacy game and its full-game line as betting-service's game and lines. In the legacy
 * Team1 is the visitor and Team2 the home side; GameLine.Spread is the favourite's handicap
 * (negative) and FavoredTeamID names the favourite. betting-service keeps the home team's
 * spread, with one price for both sides: the home side's.
 */
export function gameFromLegacy(row) {
  const code = sportCode(row.sportType, row.sportSubType)
  const game = {
    sport: code,
    legacyGameNum: row.gameNum,
    awayTeam: String(row.team1).trim(),
    homeTeam: String(row.team2).trim(),
    gameDate: new Date(row.gameDateUtc).toISOString(),
    rotationNumber: row.team1RotNum === null || row.team1RotNum === undefined ? null : String(row.team1RotNum),
    spread: null,
    total: null,
    moneyLine: null,
  }

  const favoured = String(row.favoredTeamId ?? '').trim()
  if (row.spread !== null && row.spread !== undefined && favoured) {
    const handicap = -Math.abs(Number(row.spread))
    const homeIsFavoured = favoured === game.homeTeam
    const homeSpread = homeIsFavoured ? handicap : -handicap
    game.spread = { spread: homeSpread === 0 ? 0 : homeSpread, juice: price(row.spreadAdj2, -110) }
  }
  if (row.totalPoints !== null && row.totalPoints !== undefined) {
    game.total = { total: Number(row.totalPoints), overJuice: price(row.ttlPtsAdj1, -110), underJuice: price(row.ttlPtsAdj2, -110) }
  }
  if (isPrice(row.moneyLine1) && isPrice(row.moneyLine2)) {
    game.moneyLine = { homeMoneyLine: Number(row.moneyLine2), awayMoneyLine: Number(row.moneyLine1) }
  }
  return game
}

const isPrice = (value) => value !== null && value !== undefined && Math.abs(Number(value)) >= 100
const price = (value, fallback) => (isPrice(value) ? Number(value) : fallback)

// ─── Teasers ─────────────────────────────────────────────────────────────────

const TIES = { 0: 'Push', 1: 'Win', 2: 'Loss' }

/** A legacy pay card price, MoneyLine:ToBase (win:risk), as American odds. */
export function americanPrice(moneyLine, toBase) {
  const win = Number(moneyLine)
  const risk = Number(toBase)
  if (!(win > 0 && risk > 0)) throw new Error(`pay card price ${moneyLine}:${toBase} is not a ratio`)
  return win < risk ? -Math.round((risk * 100) / win) : Math.round((win * 100) / risk)
}

/**
 * A legacy teaser (TeaserSpecs with its TeaserSportSpecs and TeaserPayCard rows) as
 * betting-service's create-teaser request. sportIds maps sport codes to sport type ids.
 * Sports betting-service does not know are left out; WagerType S is the spread, L the total.
 */
export function teaserRequest(teaser, sportIds) {
  const sportRules = []
  const seen = new Set()
  for (const rule of teaser.sportRules ?? []) {
    if (rule.allow === false || rule.allow === 0) continue
    const code = sportCode(rule.sportType, rule.sportSubType)
    const sportTypeId = code ? sportIds.get(code) : undefined
    const itemType = { S: 'Spread', L: 'Total' }[String(rule.wagerType ?? '').trim().toUpperCase()]
    if (!sportTypeId || !itemType) continue
    const key = `${sportTypeId}:${itemType}`
    if (seen.has(key)) continue
    seen.add(key)
    sportRules.push({ sportTypeId, itemType, points: Number(rule.points) })
  }
  return {
    name: String(teaser.name).trim(),
    description: teaser.description ? String(teaser.description).trim() : null,
    ties: TIES[teaser.ties ?? 0] ?? 'Push',
    minPicks: teaser.minPicks,
    maxPicks: teaser.maxPicks,
    isBaseOffering: String(teaser.baseOfferingFlag ?? 'Y').trim().toUpperCase() !== 'N',
    sportRules,
    payCard: (teaser.payCard ?? [])
      .filter((entry) => entry.gamesPicked >= teaser.minPicks && entry.gamesPicked <= teaser.maxPicks)
      .map((entry) => ({ legsPicked: entry.gamesPicked, legsWon: entry.gamesWon, price: americanPrice(entry.moneyLine, entry.toBase) })),
  }
}
