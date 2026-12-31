import type React from "react"
import { useGetPilotReport } from "@/api/generated/endpoints/pilot-report/pilot-report"
import type { PilotReportResponse, ReportSource } from "@/api/generated/model"
import { ErrorText, PageHeader } from "@/components/ui/field"
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table"
import { outcomes } from "@/lib/accuracy"
import { errorMessage, formatDay, formatMinutes, formatShare } from "@/lib/forms"
import { addUp, bySource, decided, type Totals } from "@/lib/pilotReport"
import { tr } from "@/lib/i18n"

const sourceNames: Record<ReportSource, string> = {
  Total: tr("Everything"),
  Desktop: tr("Tray app"),
  Browser: tr("Browser extension"),
  Mail: tr("Sent mail"),
  Calendar: tr("Calendar"),
  Other: tr("Other sources together"),
}

const Figure: React.FC<{ label: string; value: string; note: string }> = ({ label, value, note }) => (
  <div className="rounded-lg border bg-card p-4">
    <dt className="text-sm text-muted-foreground">{label}</dt>
    <dd className="text-2xl font-semibold tabular-nums">{value}</dd>
    <dd className="text-xs text-muted-foreground">{note}</dd>
  </div>
)

/** The mistakes that matter most, each as a share of what people decided on. */
const columns: { label: string; pick: (t: Totals) => number }[] = [
  { label: tr("Unchanged"), pick: (t) => t.unchanged },
  { label: outcomes.TimeChanged.label, pick: (t) => t.timeChanged },
  { label: tr("No client"), pick: (t) => t.clientMissing },
  { label: outcomes.ClientChanged.label, pick: (t) => t.clientChanged },
  { label: tr("Dossier corrected"), pick: (t) => t.dossierMissing + t.dossierChanged },
  { label: tr("Split"), pick: (t) => t.split },
  { label: outcomes.NotWork.label, pick: (t) => t.notWork },
]

const Heads: React.FC<{ first: string }> = ({ first }) => (
  <TableHeader>
    <TableRow>
      <TableHead>{first}</TableHead>
      <TableHead className="text-right">{tr("Suggestions")}</TableHead>
      {columns.map((c) => (
        <TableHead key={c.label} className="text-right">
          {c.label}
        </TableHead>
      ))}
    </TableRow>
  </TableHeader>
)

const Shares: React.FC<{ totals: Totals }> = ({ totals }) => (
  <>
    <TableCell className="text-right tabular-nums">{decided(totals)}</TableCell>
    {columns.map((c) => (
      <TableCell key={c.label} className="text-right tabular-nums">
        {formatShare(c.pick(totals), decided(totals))}
      </TableCell>
    ))}
  </>
)

const Report: React.FC<{ report: PilotReportResponse }> = ({ report }) => {
  if (!report.from)
    return (
      <p className="max-w-2xl text-sm">
        {tr("The pilot report is off, so nothing is counted. A firm admin switches it on under Firm settings. Tell everyone who works with Midiora first: each of them reads on My data what is counted.")}
      </p>
    )

  const counted = report.weeks.flatMap((w) => (w.total ? [w.total] : []))
  const all = addUp(counted)
  const sources = bySource(report.weeks)

  return (
    <div className="space-y-8">
      <p className="max-w-3xl text-sm text-muted-foreground">
        {tr("On since {0}. Whole weeks only. Each is counted once, the night after people had three days to finish it, and never changes after that. The next one follows from {1}. A week in which fewer than {2} people decided on suggestions is not shown.", formatDay(report.from), formatDay(report.next), report.minPeople)}
      </p>

      {counted.length > 0 && (
        <>
          <dl className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
            <Figure
              label={tr("Booked unchanged")}
              value={formatShare(all.unchanged, decided(all))}
              note={tr("{0} of {1} suggestions", all.unchanged, decided(all))}
            />
            <Figure
              label={tr("Time without a client")}
              value={formatShare(all.noClientMinutes, all.suggestedMinutes)}
              note={tr("{0} that people gave a client themselves", formatMinutes(all.noClientMinutes))}
            />
            <Figure
              label={tr("Time corrected")}
              value={formatMinutes(all.correctedMinutes)}
              note={tr("{0} suggested, {1} booked", formatMinutes(all.suggestedMinutes), formatMinutes(all.bookedMinutes))}
            />
            <Figure
              label={tr("Days finished")}
              value={formatShare(all.daysFinished, all.days)}
              note={tr("{0} of {1} days, {2} suggestions left open", all.daysFinished, all.days, all.open)}
            />
          </dl>

          <section>
            <h2 className="mb-2 text-lg font-semibold">{tr("Per source")}</h2>
            {sources.length > 0 && counted.length > report.weeks.filter((w) => w.sources.length > 0).length && (
              <p className="mb-2 text-sm text-muted-foreground">{tr("Without the weeks in which too few people used each source.")}</p>
            )}
            {sources.length > 0 ? (
              <Table>
                <Heads first={tr("Source")} />
                <TableBody>
                  {sources.map((s) => (
                    <TableRow key={s.source}>
                      <TableCell>{sourceNames[s.source]}</TableCell>
                      <Shares totals={s.totals} />
                    </TableRow>
                  ))}
                </TableBody>
              </Table>
            ) : (
              <p className="text-sm text-muted-foreground">{tr("Too few people used each source to show them apart.")}</p>
            )}
          </section>
        </>
      )}

      <section>
        <h2 className="mb-2 text-lg font-semibold">{tr("Per week")}</h2>
        <Table>
          <Heads first={tr("Week from")} />
          <TableBody>
            {report.weeks.map((w) => (
              <TableRow key={w.monday}>
                <TableCell className="whitespace-nowrap">
                  {formatDay(w.monday)}
                  {w.total && <span className="ml-2 text-xs text-muted-foreground">{tr("{0} people", w.total.people)}</span>}
                </TableCell>
                {w.total ? (
                  <Shares totals={w.total} />
                ) : (
                  <TableCell colSpan={columns.length + 1} className="text-muted-foreground">
                    {tr("Not shown: fewer than {0} people decided on suggestions.", report.minPeople)}
                  </TableCell>
                )}
              </TableRow>
            ))}
            {report.weeks.length === 0 && (
              <TableRow>
                <TableCell colSpan={columns.length + 2} className="text-center text-muted-foreground">
                  {tr("No week was counted yet.")}
                </TableCell>
              </TableRow>
            )}
          </TableBody>
        </Table>
      </section>

      <p className="max-w-3xl text-sm text-muted-foreground">
        {tr("These numbers show what people accepted, not whether it was right. Compare them with the week in which everyone kept their own notes, and with what people tell you.")}
      </p>
    </div>
  )
}

/** How suggestions ended in the whole firm. Never about a person, a team or a client. For partners. */
const PilotReportView: React.FC = () => {
  const query = useGetPilotReport()
  return (
    <div>
      <PageHeader title={tr("Pilot report")} description={tr("How well Midiora's suggestions fit, for the whole firm together. Never per person or client.")} />
      <ErrorText>{query.error ? errorMessage(query.error) : null}</ErrorText>
      {query.data && <Report report={query.data.data} />}
    </div>
  )
}

export default PilotReportView
