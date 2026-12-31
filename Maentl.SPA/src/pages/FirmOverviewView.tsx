import type React from "react"
import { useState } from "react"
import { Link } from "react-router"
import { useGetFirmOverview } from "@/api/generated/endpoints/time-entries/time-entries"
import type { OverviewTotals } from "@/api/generated/model"
import PeriodButtons from "@/components/PeriodButtons"
import { ErrorText, Field, PageHeader } from "@/components/ui/field"
import { Input } from "@/components/ui/input"
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table"
import { errorMessage, formatDay, formatMinutes, formatMoney, formatShare, isoDate, monthStart } from "@/lib/forms"
import { tr } from "@/lib/i18n"
import { trNodes } from "@/lib/trNodes"

const Figure: React.FC<{ label: string; value: string; note?: string }> = ({ label, value, note }) => (
  <div className="rounded-lg border bg-card p-4">
    <dt className="text-sm text-muted-foreground">{label}</dt>
    <dd className="text-2xl font-semibold">{value}</dd>
    {note && <dd className="text-xs text-muted-foreground">{note}</dd>}
  </div>
)

const waitingSince = (t: OverviewTotals) => (t.oldestWaiting ? tr("oldest from {0}", formatDay(t.oldestWaiting)) : undefined)

const Row: React.FC<{ name: string; members?: number; totals: OverviewTotals }> = ({ name, members, totals }) => (
  <TableRow>
    <TableCell>
      {name}
      {members !== undefined && (
        <span className="ml-2 text-xs text-muted-foreground">
          {members} {members === 1 ? tr("person") : tr("people")}
        </span>
      )}
    </TableCell>
    <TableCell className="text-right tabular-nums">{formatMinutes(totals.minutes)}</TableCell>
    <TableCell className="text-right tabular-nums">{formatShare(totals.billableMinutes, totals.minutes)}</TableCell>
    <TableCell className="text-right tabular-nums">{formatMoney(totals.amount)}</TableCell>
    <TableCell>
      {totals.waiting === 0 ? "–" : totals.waiting}
      {totals.oldestWaiting && <span className="ml-2 text-xs text-muted-foreground">{waitingSince(totals)}</span>}
    </TableCell>
  </TableRow>
)

/** Confirmed time of the whole firm, added up per team. For partners. */
const FirmOverviewView: React.FC = () => {
  const [today] = useState(() => isoDate(new Date()))
  const [from, setFrom] = useState(() => monthStart())
  const [to, setTo] = useState(today)
  const complete = from !== "" && to !== "" && from <= to
  const overview = useGetFirmOverview({ from, to }, { query: { enabled: complete, placeholderData: (previous) => previous } })
  const data = overview.data?.data

  return (
    <div>
      <PageHeader title={tr("Firm overview")} description={tr("Confirmed time of the whole firm, per team. Drafts are not counted.")} />

      <div className="mb-4 flex flex-wrap items-end gap-4">
        <PeriodButtons
          from={from}
          to={to}
          onPick={(period) => {
            setFrom(period.from)
            setTo(period.to)
          }}
        />
        <Field label={tr("From")}>
          <Input type="date" min="2000-01-01" max={to || today} value={from} onChange={(e) => setFrom(e.target.value)} />
        </Field>
        <Field label={tr("To")}>
          <Input type="date" min={from || "2000-01-01"} max={today} value={to} onChange={(e) => setTo(e.target.value)} />
        </Field>
      </div>

      <ErrorText>
        {!complete ? tr("Choose a first and a last day, in that order.") : overview.error ? errorMessage(overview.error) : null}
      </ErrorText>
      {data && (
        <>
          <dl className="mb-6 grid gap-4 sm:grid-cols-2 xl:grid-cols-4">
            <Figure label={tr("Confirmed time")} value={formatMinutes(data.total.minutes)} />
            <Figure label={tr("Billable share")} value={formatShare(data.total.billableMinutes, data.total.minutes)} />
            <Figure label={tr("Billable amount")} value={formatMoney(data.total.amount)} />
            <Figure label={tr("Waiting for approval, any date")} value={String(data.total.waiting)} note={waitingSince(data.total)} />
          </dl>
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>{tr("Team")}</TableHead>
                <TableHead className="text-right">{tr("Confirmed")}</TableHead>
                <TableHead className="text-right">{tr("Billable")}</TableHead>
                <TableHead className="text-right">{tr("Amount")}</TableHead>
                <TableHead>{tr("Waiting for approval")}</TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {data.teams.map((t) => (
                <Row key={t.id} name={t.name} members={t.members} totals={t.totals} />
              ))}
              {(data.noTeam.minutes > 0 || data.noTeam.waiting > 0) && <Row name={tr("Not in a team")} totals={data.noTeam} />}
            </TableBody>
          </Table>
          <p className="mt-4 text-sm text-muted-foreground">
            {trNodes("Someone in two teams counts in both rows, and once in the figures above. See {0} for the hours per person.", <Link className="underline" to="/reports/team-week">
              {tr("Team week")}
            </Link>)}
          </p>
        </>
      )}
    </div>
  )
}

export default FirmOverviewView
