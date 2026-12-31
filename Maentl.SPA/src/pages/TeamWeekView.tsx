import type React from "react"
import { useState } from "react"
import { Link } from "react-router"
import { ChevronLeft, ChevronRight } from "lucide-react"
import { useGetTeamWeek } from "@/api/generated/endpoints/time-entries/time-entries"
import type { TeamWeekPerson } from "@/api/generated/model"
import { Button } from "@/components/ui/button"
import { Badge, ErrorText, Field, PageHeader, Select } from "@/components/ui/field"
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table"
import { addDays, errorMessage, formatDay, formatMinutes, formatShare, isoDate } from "@/lib/forms"
import { locale, tr } from "@/lib/i18n"

const weekday = (day: string) =>
  new Intl.DateTimeFormat(locale, { weekday: "short", day: "numeric", month: "numeric" }).format(new Date(`${day}T12:00:00`))

const Status: React.FC<{ person: TeamWeekPerson; waiting: number; monday: string }> = ({ person, waiting, monday }) => (
  <div className="flex flex-wrap items-center gap-2">
    {person.emptyDays > 0 && (
      <Badge tone="amber">
        {tr("{0} {1} open", person.emptyDays, person.emptyDays === 1 ? tr("day") : tr("days"))}
      </Badge>
    )}
    {waiting > 0 &&
      (person.canApprove ? (
        <Link
          className="text-sm font-medium text-blue-700 underline"
          to={`/approvals?${new URLSearchParams({ user: person.userId, from: monday, to: addDays(monday, 6) })}`}
        >
          {tr("{0} to approve", waiting)}
        </Link>
      ) : (
        <Badge tone="blue">{tr("{0} waiting", waiting)}</Badge>
      ))}
    {person.emptyDays === 0 && waiting === 0 && person.days.some((d) => d.minutes > 0) && <Badge tone="green">{tr("Done")}</Badge>}
  </div>
)

/** Confirmed hours per person per day. What people still have in their inbox or as a draft never gets here. */
const TeamWeekView: React.FC = () => {
  const [today] = useState(() => isoDate(new Date()))
  const [day, setDay] = useState(today)
  const [teamId, setTeamId] = useState("")
  const week = useGetTeamWeek({ day }, { query: { placeholderData: (previous) => previous } })
  const data = week.data?.data
  const people = (data?.people ?? []).filter((p) => !teamId || p.teamIds.includes(teamId))
  const dates = data ? Array.from({ length: 7 }, (_, i) => addDays(data.monday, i)) : []

  return (
    <div>
      <PageHeader
        title={tr("Team week")}
        description={tr("Confirmed hours per person. An open day is a weekday without confirmed time; captured activity and drafts stay private.")}
      />

      <div className="mb-4 flex flex-wrap items-end gap-4">
        <Field label={tr("Team")}>
          <Select className="w-56" value={teamId} onChange={(e) => setTeamId(e.target.value)}>
            <option value="">{tr("Everyone I can see")}</option>
            {data?.teams.map((t) => (
              <option key={t.id} value={t.id}>
                {t.name}
              </option>
            ))}
          </Select>
        </Field>
        <div className="flex items-center gap-2">
          <Button variant="outline" size="icon" aria-label={tr("Previous week")} onClick={() => setDay(addDays(day, -7))}>
            <ChevronLeft />
          </Button>
          <span className="min-w-52 text-center text-sm" aria-live="polite">
            {data && `${formatDay(data.monday)} – ${formatDay(addDays(data.monday, 6))}`}
          </span>
          <Button
            variant="outline"
            size="icon"
            aria-label={tr("Next week")}
            disabled={!data || addDays(data.monday, 7) > today}
            onClick={() => setDay(addDays(day, 7))}
          >
            <ChevronRight />
          </Button>
          <Button variant="ghost" onClick={() => setDay(today)}>
            {tr("This week")}
          </Button>
        </div>
      </div>

      <ErrorText>{week.error ? errorMessage(week.error) : null}</ErrorText>
      <Table>
        <TableHeader>
          <TableRow>
            <TableHead>{tr("Colleague")}</TableHead>
            {dates.map((d) => (
              <TableHead key={d} className="whitespace-nowrap px-2 text-right">
                {weekday(d)}
              </TableHead>
            ))}
            <TableHead className="text-right">{tr("Total")}</TableHead>
            <TableHead className="text-right">{tr("Billable")}</TableHead>
            <TableHead>{tr("Status")}</TableHead>
          </TableRow>
        </TableHeader>
        <TableBody>
          {people.map((p) => {
            const total = p.days.reduce((sum, d) => sum + d.minutes, 0)
            const billable = p.days.reduce((sum, d) => sum + d.billableMinutes, 0)
            return (
              <TableRow key={p.userId}>
                <TableCell>{p.displayName}</TableCell>
                {p.days.map((d) => (
                  <TableCell key={d.date} className="whitespace-nowrap px-2 text-right tabular-nums">
                    {d.minutes > 0 ? formatMinutes(d.minutes) : <span className="text-muted-foreground">–</span>}
                  </TableCell>
                ))}
                <TableCell className="whitespace-nowrap text-right font-medium tabular-nums">{formatMinutes(total)}</TableCell>
                <TableCell className="text-right tabular-nums">{formatShare(billable, total)}</TableCell>
                <TableCell>
                  <Status person={p} waiting={p.days.reduce((sum, d) => sum + d.waiting, 0)} monday={data!.monday} />
                </TableCell>
              </TableRow>
            )
          })}
          {data && people.length === 0 && (
            <TableRow>
              <TableCell colSpan={11} className="text-center text-muted-foreground">
                {tr("Nobody to show. A firm admin puts people in teams and says who leads them.")}
              </TableCell>
            </TableRow>
          )}
        </TableBody>
      </Table>
    </div>
  )
}

export default TeamWeekView
