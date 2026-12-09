'use strict'

import { REPORT_RANGE_LABELS, type ReportRange } from '@/lib/reportRanges'

interface RangeFilterProps<T extends ReportRange | 'all'> {
  /** What the group is for, read out by screen readers ("Period"). */
  label: string
  ranges: readonly T[]
  value: T
  onChange: (range: T) => void
}

/** A row of period buttons (Today, This week, ...); the chosen one is pressed. */
export function RangeFilter<T extends ReportRange | 'all'>({ label, ranges, value, onChange }: RangeFilterProps<T>): React.ReactElement {
  return (
    <div role="group" aria-label={label} className="flex flex-wrap gap-2">
      {ranges.map((range) => (
        <button
          key={range}
          type="button"
          aria-pressed={value === range}
          onClick={() => onChange(range)}
          className={`rounded-full px-3 py-1 text-xs font-semibold ring-1 transition-colors ${
            value === range ? 'bg-slate-900 text-white ring-slate-900' : 'bg-white text-slate-600 ring-slate-200 hover:text-slate-900'
          }`}
        >
          {range === 'all' ? 'All' : REPORT_RANGE_LABELS[range as ReportRange]}
        </button>
      ))}
    </div>
  )
}
