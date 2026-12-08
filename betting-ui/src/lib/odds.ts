'use strict'

/** Spread points as a board shows them: "+3", "-3.5", and "PK" for a pick-em. */
export function boardPoints(points: number): string {
  if (points === 0) return 'PK'
  return points > 0 ? `+${points}` : `${points}`
}

/** An American price with its sign: "+130", "-150". */
export function signedPrice(price: number): string {
  return price > 0 ? `+${price}` : `${price}`
}
