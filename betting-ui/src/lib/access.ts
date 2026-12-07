'use strict'

/**
 * What the signed-in user may do in COG Betting. Mirrors betting-service: agents and Admin act by
 * role (agents within their own tree); staff (Employee) logins act on the whole book by the
 * permissions auth-service gives their role. The server enforces all of it; the UI only hides
 * what would be refused.
 */

export interface AccessSubject {
  roles: readonly string[]
  permissions: readonly string[]
  userType: string | null
}

export interface BettingAccess {
  /** Review pending wagers: an agent its own tree, Admin and staff with Wagers.Read any agent. */
  canReviewWagers: boolean
  /** Pick the agent whose wagers to review (no agent of one's own to start from). */
  picksAgentToReview: boolean
  /** Line Shades page: lines managers, Admin, master agents, agents, staff with Lines.Shade. */
  canShade: boolean
  /** Set spreads, moneylines and totals: lines managers, Admin, staff with Lines.Write. */
  canSetLines: boolean
  /** Create and edit games and periods, start and finish them: lines managers and Admin. */
  canManageGames: boolean
  /** Grade a game: lines managers, Admin, staff with Wagers.Grade. */
  canGradeGames: boolean
  /** Sport types: Admin (lines managers see them). */
  canSeeSportTypes: boolean
  /** The Lines Manager section of the menu. */
  canSeeLinesManager: boolean
}

const AGENT_ROLES = ['MasterAgent', 'Agent', 'SubAgent']
/** Roles tied to one hierarchy or account: an Employee holding one gets no staff rights. */
const NON_STAFF_ROLES = [...AGENT_ROLES, 'CustomerWeb']

export function bettingAccess({ roles, permissions, userType }: AccessSubject): BettingAccess {
  const hasRole = (...candidates: string[]) => candidates.some((r) => roles.includes(r))
  const isStaff = userType === 'Employee' && !hasRole(...NON_STAFF_ROLES)
  const staff = (...needed: string[]) => isStaff && needed.some((p) => permissions.includes(p))

  const isAdmin = hasRole('Admin')
  const isLinesManager = hasRole('LinesManager')
  // An agent role counts on an agent login (and on one whose type is not known yet), never on staff.
  const isAgent = userType !== 'Employee' && hasRole(...AGENT_ROLES)
  const reviewsAnyAgent = isAdmin || staff('Wagers.Read')

  const canSetLines = isAdmin || isLinesManager || staff('Lines.Write')
  const canManageGames = isAdmin || isLinesManager
  const canGradeGames = isAdmin || isLinesManager || staff('Wagers.Grade')

  return {
    canReviewWagers: isAgent || reviewsAnyAgent,
    picksAgentToReview: !isAgent && reviewsAnyAgent,
    canShade: isAdmin || isLinesManager || (isAgent && hasRole('MasterAgent', 'Agent')) || staff('Lines.Shade'),
    canSetLines,
    canManageGames,
    canGradeGames,
    canSeeSportTypes: canManageGames,
    canSeeLinesManager: canSetLines || canManageGames || canGradeGames,
  }
}
