import type React from "react"
import { ChevronLeft, ChevronRight } from "lucide-react"
import { useGetTimeTodo, useListMyTimeEntries } from "@/api/generated/endpoints/time-entries/time-entries"
import { Button } from "@/components/ui/button"
import { formatMinutes } from "@/lib/forms"
import { addDays, isoDate, weekStart } from "@/lib/period"
import { cn } from "@/lib/utils"
import { locale, tr } from "@/lib/i18n"

const weekday = new Intl.DateTimeFormat(locale, { weekday: "short" })
const dayMonth = new Intl.DateTimeFormat(locale, { day: "numeric", month: "short" })

interface WeekStripProps {
  /** The week shown is the one with this day. */
  day: string
  /** The days that are chosen now. */
  from: string
  to: string
  onDay: (day: string) => void
  /** Another week, given as its Monday. */
  onWeek: (monday: string) => void
}

/**
 * One's own week: the time written per day, and which days still have no confirmed time. The server decides what
 * an open day is (Monday to Friday, the last two weeks), the same as in the sentence on My time.
 */
const WeekStrip: React.FC<WeekStripProps> = ({ day, from, to, onDay, onWeek }) => {
  const today = isoDate(new Date())
  const monday = weekStart(day)
  const days = Array.from({ length: 7 }, (_, i) => addDays(monday, i))
  const entries = useListMyTimeEntries({ from: monday, to: days[6] }).data?.data
  const open = useGetTimeTodo().data?.data.openDays ?? []

  return (
    <div role="group" aria-label={tr("Week")} className="mb-4 flex items-stretch gap-1 overflow-x-auto rounded-lg border bg-card p-1.5 shadow-sm">
      <Button variant="ghost" size="sm" className="h-auto px-2" aria-label={tr("Previous week")} disabled={monday <= "2000-01-03"} onClick={() => onWeek(addDays(monday, -7))}>
        <ChevronLeft />
      </Button>
      {days.map((d) => {
        const date = new Date(`${d}T12:00:00`)
        const minutes = (entries ?? []).filter((e) => e.workDate === d).reduce((sum, e) => sum + e.actualMinutes, 0)
        const isOpen = open.includes(d)
        const chosen = d >= from && d <= to
        return (
          <button
            key={d}
            type="button"
            aria-pressed={chosen}
            aria-current={d === today ? "date" : undefined}
            disabled={d > today}
            onClick={() => onDay(d)}
            className={cn(
              "flex min-w-20 flex-1 flex-col items-center gap-0.5 rounded-md px-1 py-2 text-sm transition-colors focus-visible:outline-2 focus-visible:outline-ring disabled:opacity-40",
              chosen ? "bg-blue-100" : "enabled:hover:bg-accent",
            )}
          >
            <span className={cn("whitespace-nowrap text-xs", d === today ? "font-semibold text-blue-700" : "text-muted-foreground")}>
              {weekday.format(date)} {dayMonth.format(date)}
            </span>
            <span className="font-semibold tabular-nums">{entries ? (minutes > 0 ? formatMinutes(minutes) : "–") : "…"}</span>
            {/* Always there, so every day is as high as the others. */}
            <span className={cn("rounded-full px-2 text-xs font-medium", isOpen && "bg-amber-100 text-amber-800")}>{isOpen ? tr("open") : "\u00a0"}</span>
          </button>
        )
      })}
      <Button variant="ghost" size="sm" className="h-auto px-2" aria-label={tr("Next week")} disabled={addDays(monday, 7) > today} onClick={() => onWeek(addDays(monday, 7))}>
        <ChevronRight />
      </Button>
    </div>
  )
}

export default WeekStrip
