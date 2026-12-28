import type React from "react"
import { useGetPilotReport } from "@/api/generated/endpoints/pilot-report/pilot-report"
import type { PilotReportResponse, ReportSource } from "@/api/generated/model"
import { ErrorText, PageHeader } from "@/components/ui/field"
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table"
import { outcomes } from "@/lib/accuracy"
import { errorMessage, formatDay, formatMinutes, formatShare } from "@/lib/forms"
import { addUp, bySource, decided, type Totals } from "@/lib/pilotReport"

const sourceNames: Record<ReportSource, string> = {
  Total: "Everything",
  Desktop: "Tray app",
  Browser: "Browser extension",
  Mail: "Sent mail",
  Calendar: "Calendar",
  Other: "Other sources together",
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
  { label: "Unchanged", pick: (t) => t.unchanged },
  { label: outcomes.TimeChanged.label, pick: (t) => t.timeChanged },
  { label: "No client", pick: (t) => t.clientMissing },
  { label: outcomes.ClientChanged.label, pick: (t) => t.clientChanged },
  { label: "Dossier corrected", pick: (t) => t.dossierMissing + t.dossierChanged },
  { label: "Split", pick: (t) => t.split },
  { label: outcomes.NotWork.label, pick: (t) => t.notWork },
]

const Heads: React.FC<{ first: string }> = ({ first }) => (
  <TableHeader>
    <TableRow>
      <TableHead>{first}</TableHead>
      <TableHead className="text-right">Suggestions</TableHead>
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
        The pilot report is off, so nothing is counted. A firm admin switches it on under Firm settings. Tell everyone who works
        with Midiora first: each of them reads on My data what is counted.
      </p>
    )

  const counted = report.weeks.flatMap((w) => (w.total ? [w.total] : []))
  const all = addUp(counted)
  const sources = bySource(report.weeks)

  return (
    <div className="space-y-8">
      <p className="max-w-3xl text-sm text-muted-foreground">
        On since {formatDay(report.from)}. Whole weeks only. Each is counted once, the night after people had three days to finish it, and
        never changes after that. The next one follows from {formatDay(report.next)}. A week in which fewer than {report.minPeople}{" "}
        people decided on suggestions is not shown.
      </p>

      {counted.length > 0 && (
        <>
          <dl className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
            <Figure
              label="Booked unchanged"
              value={formatShare(all.unchanged, decided(all))}
              note={`${all.unchanged} of ${decided(all)} suggestions`}
            />
            <Figure
              label="Time without a client"
              value={formatShare(all.noClientMinutes, all.suggestedMinutes)}
              note={`${formatMinutes(all.noClientMinutes)} that people gave a client themselves`}
            />
            <Figure
              label="Time corrected"
              value={formatMinutes(all.correctedMinutes)}
              note={`${formatMinutes(all.suggestedMinutes)} suggested, ${formatMinutes(all.bookedMinutes)} booked`}
            />
            <Figure
              label="Days finished"
              value={formatShare(all.daysFinished, all.days)}
              note={`${all.daysFinished} of ${all.days} days, ${all.open} suggestions left open`}
            />
          </dl>

          <section>
            <h2 className="mb-2 text-lg font-semibold">Per source</h2>
            {sources.length > 0 && counted.length > report.weeks.filter((w) => w.sources.length > 0).length && (
              <p className="mb-2 text-sm text-muted-foreground">Without the weeks in which too few people used each source.</p>
            )}
            {sources.length > 0 ? (
              <Table>
                <Heads first="Source" />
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
              <p className="text-sm text-muted-foreground">Too few people used each source to show them apart.</p>
            )}
          </section>
        </>
      )}

      <section>
        <h2 className="mb-2 text-lg font-semibold">Per week</h2>
        <Table>
          <Heads first="Week from" />
          <TableBody>
            {report.weeks.map((w) => (
              <TableRow key={w.monday}>
                <TableCell className="whitespace-nowrap">
                  {formatDay(w.monday)}
                  {w.total && <span className="ml-2 text-xs text-muted-foreground">{w.total.people} people</span>}
                </TableCell>
                {w.total ? (
                  <Shares totals={w.total} />
                ) : (
                  <TableCell colSpan={columns.length + 1} className="text-muted-foreground">
                    Not shown: fewer than {report.minPeople} people decided on suggestions.
                  </TableCell>
                )}
              </TableRow>
            ))}
            {report.weeks.length === 0 && (
              <TableRow>
                <TableCell colSpan={columns.length + 2} className="text-center text-muted-foreground">
                  No week was counted yet.
                </TableCell>
              </TableRow>
            )}
          </TableBody>
        </Table>
      </section>

      <p className="max-w-3xl text-sm text-muted-foreground">
        These numbers show what people accepted, not whether it was right. Compare them with the week in which everyone kept their
        own notes, and with what people tell you.
      </p>
    </div>
  )
}

/** How suggestions ended in the whole firm. Never about a person, a team or a client. For partners. */
const PilotReportView: React.FC = () => {
  const query = useGetPilotReport()
  return (
    <div>
      <PageHeader title="Pilot report" description="How well Midiora's suggestions fit, for the whole firm together. Never per person or client." />
      <ErrorText>{query.error ? errorMessage(query.error) : null}</ErrorText>
      {query.data && <Report report={query.data.data} />}
    </div>
  )
}

export default PilotReportView
