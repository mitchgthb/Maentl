import type React from "react"
import { useState } from "react"
import { Link } from "react-router"
import { Download } from "lucide-react"
import { getMyNotesTemplateUrl, useCompareMyNotes, useGetMyAccuracy } from "@/api/generated/endpoints/accuracy/accuracy"
import type { ActivitySource, NotePart, NotesResult, SuggestionOutcome } from "@/api/generated/model"
import { Button } from "@/components/ui/button"
import { ShowMore } from "@/components/ui/show-more"
import { useShowMore } from "@/lib/showMore"
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card"
import { Badge, ErrorText, Field, PageHeader } from "@/components/ui/field"
import { Input } from "@/components/ui/input"
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table"
import { outcomes, slack, sourceNames } from "@/lib/accuracy"
import { addDays, errorMessage, formatDay, formatMinutes, formatShare, isoDate } from "@/lib/forms"

const maxBytes = 1024 * 1024 // same limit as the server

const clock = (value: string) => new Intl.DateTimeFormat("nl-NL", { timeStyle: "short" }).format(new Date(value))

const When: React.FC<{ from: string; to: string }> = ({ from, to }) => (
  <TableCell className="whitespace-nowrap">
    {formatDay(from)}
    <span className="block text-xs text-muted-foreground">
      {clock(from)} – {clock(to)}
    </span>
  </TableCell>
)

/** Where a suggestion came from and why Midiora chose it: what is needed to fix it. */
const Why: React.FC<{ title: string | null; reason: string; sources: ActivitySource[] }> = ({ title, reason, sources }) => (
  <>
    {title && <span className="block [overflow-wrap:anywhere]">{title}</span>}
    <span className="block text-xs text-muted-foreground">
      {[sources.map((s) => sourceNames[s]).join(", "), reason].filter(Boolean).join(" · ")}
    </span>
  </>
)

const Figure: React.FC<{ label: string; value: string; note?: string }> = ({ label, value, note }) => (
  <div className="rounded-md border p-3">
    <div className="text-xs text-muted-foreground">{label}</div>
    <div className="text-xl font-semibold tabular-nums">{value}</div>
    {note && <div className="text-xs text-muted-foreground">{note}</div>}
  </div>
)

const Part: React.FC<{ part: NotePart }> = ({ part }) => (
  <div className="mb-2 last:mb-0">
    {formatMinutes(part.minutes)} {part.client ?? "without a client"}
    <Why title={part.title} reason={part.reason} sources={part.sources} />
  </div>
)

const NotesOutcome: React.FC<{ result: NotesResult }> = ({ result }) => {
  const [all, setAll] = useState(false)
  const sum = (pick: (d: NotesResult["days"][number]) => number) => result.days.reduce((n, d) => n + pick(d), 0)
  const noted = sum((d) => d.noted)
  const shown = result.notes.filter((n) => all || n.minutes - n.right > slack)
  const extra = result.extra.filter((p) => all || p.minutes > slack)
  const unopened = result.days.filter((d) => d.suggestions === 0)

  return (
    <div className="space-y-4">
      {result.problems.length > 0 && (
        <div className="text-sm text-amber-700">
          <p>These rows were left out:</p>
          <ul className="list-disc pl-5">
            {result.problems.map((p) => (
              <li key={`${p.row}-${p.message}`}>
                Row {p.row}: {p.message}
              </li>
            ))}
          </ul>
        </div>
      )}
      {unopened.length > 0 && (
        <p className="text-sm text-amber-700">
          No suggestions on {unopened.map((d) => formatDay(d.date)).join(", ")}. Open that day in your{" "}
          <Link to="/inbox" className="underline">
            inbox
          </Link>{" "}
          first, then compare again.
        </p>
      )}
      {noted > 0 && (
        <>
          <div className="grid gap-3 sm:grid-cols-3 lg:grid-cols-6">
            <Figure label="In your notes" value={formatMinutes(noted)} />
            <Figure label="Right client" value={formatShare(sum((d) => d.right), noted)} note={formatMinutes(sum((d) => d.right))} />
            <Figure label="Wrong client" value={formatMinutes(sum((d) => d.wrongClient))} />
            <Figure label="No client found" value={formatMinutes(sum((d) => d.noClient))} />
            <Figure label="Missed" value={formatMinutes(sum((d) => d.missed))} />
            <Figure label="Not in your notes" value={formatMinutes(sum((d) => d.extra))} />
          </div>
          <label className="flex items-center gap-2 text-sm">
            <input type="checkbox" checked={all} onChange={(e) => setAll(e.target.checked)} />
            Also show what was right, or no more than {slack} minutes off
          </label>
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>When</TableHead>
                <TableHead>Your notes</TableHead>
                <TableHead>What Midiora suggested</TableHead>
                <TableHead>Difference</TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {shown.map((n) => (
                <TableRow key={n.row} className="align-top">
                  <When from={n.startedAt} to={n.endedAt} />
                  <TableCell>
                    {formatMinutes(n.minutes)} {n.client ?? "without a client"}
                    {n.what && <span className="block [overflow-wrap:anywhere] text-xs text-muted-foreground">{n.what}</span>}
                  </TableCell>
                  <TableCell className="min-w-56">
                    {n.suggested.length === 0 ? "Nothing" : n.suggested.map((p, i) => <Part key={i} part={p} />)}
                  </TableCell>
                  <TableCell>
                    <div className="flex flex-wrap gap-1">
                      {n.wrongClient > 0 && <Badge tone="red">{formatMinutes(n.wrongClient)} wrong client</Badge>}
                      {n.noClient > 0 && <Badge tone="amber">{formatMinutes(n.noClient)} no client</Badge>}
                      {n.missed > 0 && <Badge tone="amber">{formatMinutes(n.missed)} missed</Badge>}
                      {n.right === n.minutes && <Badge tone="green">Right</Badge>}
                    </div>
                  </TableCell>
                </TableRow>
              ))}
              {extra.map((p, i) => (
                <TableRow key={`extra-${i}`} className="align-top">
                  <When from={p.startedAt} to={p.endedAt} />
                  <TableCell>Nothing</TableCell>
                  <TableCell>
                    <Part part={p} />
                  </TableCell>
                  <TableCell>
                    <Badge>{formatMinutes(p.minutes)} not in your notes</Badge>
                  </TableCell>
                </TableRow>
              ))}
              {shown.length + extra.length === 0 && (
                <TableRow>
                  <TableCell colSpan={4} className="text-center text-muted-foreground">
                    Everything fits your notes, give or take {slack} minutes.
                  </TableCell>
                </TableRow>
              )}
            </TableBody>
          </Table>
        </>
      )}
    </div>
  )
}

const NotesCard: React.FC = () => {
  const [file, setFile] = useState<File | null>(null)
  const [fileError, setFileError] = useState<string | null>(null)
  const compare = useCompareMyNotes()

  const choose = (f: File | null) => {
    compare.reset()
    setFile(null)
    setFileError(null)
    if (f && !/\.(csv|xlsx)$/i.test(f.name)) return setFileError("Choose a .csv or .xlsx file.")
    if (f && f.size > maxBytes) return setFileError("The file is larger than 1 MB.")
    setFile(f)
  }

  return (
    <Card>
      <CardHeader>
        <CardTitle>Compare with your own notes</CardTitle>
        <CardDescription>
          Write down during the day when you started and stopped, and for which client, before you look at the inbox. Leave the
          client empty for internal work. The comparison looks at what Midiora suggested, not at what you corrected. Midiora
          only reads the file and keeps nothing of it.
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-4">
        <div className="flex flex-wrap items-center gap-3">
          <input
            type="file"
            accept=".csv,.xlsx,text/csv,application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
            onChange={(e) => choose(e.target.files?.[0] ?? null)}
            aria-label="Your notes"
            className="text-sm"
          />
          <Button disabled={!file || compare.isPending} onClick={() => file && compare.mutate({ data: { file } })}>
            Compare
          </Button>
          <Button variant="link" asChild>
            <a href={getMyNotesTemplateUrl()} download>
              <Download /> Template
            </a>
          </Button>
        </div>
        <ErrorText>{fileError ?? (compare.error ? errorMessage(compare.error) : null)}</ErrorText>
        {compare.data && <NotesOutcome result={compare.data.data} />}
      </CardContent>
    </Card>
  )
}

/** How accurate the suggestions were, for the person they were made for. Nobody else can open this. */
const AccuracyView: React.FC = () => {
  const [today] = useState(() => isoDate(new Date()))
  const [from, setFrom] = useState(() => addDays(today, -6))
  const [to, setTo] = useState(today)
  const [all, setAll] = useState(false)
  const complete = from !== "" && to !== "" && from <= to
  const query = useGetMyAccuracy({ from, to }, { query: { enabled: complete } })
  const result = query.data?.data
  const rows = result?.rows ?? []
  const order = Object.keys(outcomes) as SuggestionOutcome[]
  const shown = rows.filter((r) => all || (r.outcome !== "Unchanged" && r.outcome !== "Open"))
  const list = useShowMore(shown, `${from} ${to} ${all}`)

  return (
    <div className="space-y-6">
      <PageHeader title="My accuracy" description="What Midiora suggested, next to what it should have been. Only you can see this page." />

      <NotesCard />

      <Card>
        <CardHeader>
          <CardTitle>What you corrected</CardTitle>
          <CardDescription>
            Suggestions you booked or rejected in your inbox. Older ones disappear with your captured activity.
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-4">
          <div className="flex flex-wrap items-end gap-4">
            <Field label="From">
              <Input type="date" min="2000-01-01" max={to || today} value={from} onChange={(e) => setFrom(e.target.value)} />
            </Field>
            <Field label="To">
              <Input type="date" min={from || "2000-01-01"} max={today} value={to} onChange={(e) => setTo(e.target.value)} />
            </Field>
            <label className="flex items-center gap-2 pb-2 text-sm">
              <input type="checkbox" checked={all} onChange={(e) => setAll(e.target.checked)} />
              Also show what was right or is still open
            </label>
          </div>
          <ErrorText>
            {!complete ? "Choose a first and a last day, in that order." : query.error ? errorMessage(query.error) : null}
          </ErrorText>
          {result && (
            <>
              <p className="text-sm">
                <strong>{formatShare(result.unchanged, result.decided)}</strong> booked unchanged: {result.unchanged} of{" "}
                {result.decided} suggestions you decided on.
              </p>
              <div className="flex flex-wrap gap-2">
                {order.map((o) => {
                  const count = rows.filter((r) => r.outcome === o).length
                  return count > 0 ? (
                    <Badge key={o} tone={outcomes[o].tone}>
                      {outcomes[o].label}: {count}
                    </Badge>
                  ) : null
                })}
              </div>
              <Table>
                <TableHeader>
                  <TableRow>
                    <TableHead>When</TableHead>
                    <TableHead>Suggested</TableHead>
                    <TableHead>Booked</TableHead>
                    <TableHead>Result</TableHead>
                    <TableHead>Why it was suggested</TableHead>
                  </TableRow>
                </TableHeader>
                <TableBody>
                  {list.visible.map((r) => (
                    <TableRow key={r.suggestionId} className="align-top">
                      <When from={r.startedAt} to={r.endedAt} />
                      <TableCell className="min-w-40">
                        {formatMinutes(r.minutes)} {r.dossier ?? r.client ?? "without a client"}
                      </TableCell>
                      <TableCell className="min-w-40">
                        {r.bookedMinutes === null
                          ? "—"
                          : `${formatMinutes(r.bookedMinutes)} ${r.bookedDossier ?? r.bookedClient ?? "without a client"}`}
                      </TableCell>
                      <TableCell className="whitespace-nowrap">
                        <Badge tone={outcomes[r.outcome].tone}>{outcomes[r.outcome].label}</Badge>
                      </TableCell>
                      <TableCell className="min-w-56">
                        <Why title={r.title} reason={r.reason} sources={r.sources} />
                      </TableCell>
                    </TableRow>
                  ))}
                  {shown.length === 0 && (
                    <TableRow>
                      <TableCell colSpan={5} className="text-center text-muted-foreground">
                        {result.decided === 0 ? "You decided on nothing in this period yet." : "You corrected nothing in this period."}
                      </TableCell>
                    </TableRow>
                  )}
                </TableBody>
              </Table>
              <ShowMore list={list} />
            </>
          )}
        </CardContent>
      </Card>
    </div>
  )
}

export default AccuracyView
