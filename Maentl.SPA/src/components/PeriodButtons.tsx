import type React from "react"
import { Button } from "@/components/ui/button"
import { periods, type Period } from "@/lib/period"
import { tr } from "@/lib/i18n"

const labels = { thisWeek: tr("This week"), lastWeek: tr("Last week"), thisMonth: tr("This month"), lastMonth: tr("Last month") }

/** The usual periods in one click, next to the two date fields. */
const PeriodButtons: React.FC<{ from: string; to: string; onPick: (period: Period) => void }> = ({ from, to, onPick }) => {
  const all = periods()
  return (
    <div role="group" aria-label={tr("Period")} className="flex flex-wrap gap-1 rounded-lg border bg-card p-1 shadow-sm">
      {(Object.keys(labels) as (keyof typeof labels)[]).map((key) => {
        const chosen = all[key].from === from && all[key].to === to
        return (
          <Button key={key} type="button" size="sm" variant={chosen ? "secondary" : "ghost"} aria-pressed={chosen} onClick={() => onPick(all[key])}>
            {labels[key]}
          </Button>
        )
      })}
    </div>
  )
}

export default PeriodButtons
