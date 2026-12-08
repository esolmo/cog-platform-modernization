'use strict'

const dollars = new Intl.NumberFormat('en-US', { style: 'currency', currency: 'USD' })

/** An amount in dollars: "$1,234.50". */
export function money(amount: number): string {
  return dollars.format(amount)
}

/** A result in dollars with its sign: "+$12.50", "-$10.00", "$0.00". */
export function signedMoney(amount: number): string {
  if (amount === 0) return money(0)
  return amount > 0 ? `+${money(amount)}` : `-${money(-amount)}`
}
