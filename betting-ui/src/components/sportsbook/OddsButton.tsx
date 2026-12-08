'use strict'

interface OddsButtonProps {
  /** The number bet on: points, a total, or a moneyline price. */
  main: string
  /** The price under a spread or total; none on a moneyline or a teaser-only line. */
  price?: string | null
  /** What the button picks, read out in full ("Chiefs +3 (-110)"). */
  label: string
  selected: boolean
  onClick: () => void
}

/** One price on the board. A picked price stays highlighted; clicking it again takes it off the slip. */
export function OddsButton({ main, price = null, label, selected, onClick }: OddsButtonProps): React.ReactElement {
  return (
    <button
      type="button"
      aria-label={label}
      aria-pressed={selected}
      onClick={onClick}
      className={`flex h-12 w-full flex-col items-center justify-center rounded-md border text-sm leading-tight transition-colors focus:outline-none focus-visible:ring-2 focus-visible:ring-indigo-500 ${
        selected
          ? 'border-indigo-600 bg-indigo-600 text-white shadow-sm'
          : 'border-slate-200 bg-white text-slate-900 hover:border-indigo-400 hover:bg-indigo-50'
      }`}
    >
      <span className="font-semibold">{main}</span>
      {price !== null && <span className={`text-xs ${selected ? 'text-indigo-100' : 'text-slate-500'}`}>{price}</span>}
    </button>
  )
}

/** The place of a price the line does not offer. */
export function NoOdds(): React.ReactElement {
  return <div aria-hidden="true" className="h-12 rounded-md border border-dashed border-slate-200 bg-slate-50" />
}
