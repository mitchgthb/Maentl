import type React from "react"
import { useState } from "react"
import { Link } from "react-router"
import { DownloadIcon } from "@/components/icons"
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
import { fromServer, reasonFromServer, recordedTitle, tr } from "@/lib/i18n"
import { trNodes } from "@/lib/trNodes"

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
    {title && <span className="block [overflow-wrap:anywhere]">{recordedTitle(title)}</span>}
    <span className="block text-xs text-muted-foreground">
      {[sources.map((s) => sourceNames[s]).join(", "), reasonFromServer(reason)].filter(Boolean).join(" · ")}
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
    {formatMinutes(part.minutes)} {part.client ?? tr("without a client")}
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
          <p>{tr("These rows were left out:")}</p>
          <ul className="list-disc pl-5">
            {result.problems.map((p) => (
              <li key={`${p.row}-${p.message}`}>
                {tr("Row {0}: {1}", p.row, fromServer(p.message))}
              </li>
            ))}
          </ul>
        </div>
      )}
      {unopened.length > 0 && (
        <p className="text-sm text-amber-700">
          {trNodes("No suggestions on {0}. Open that day in your {1} first, then compare again.", unopened.map((d) => formatDay(d.date)).join(", "), <Link to="/inbox" className="underline">
            {tr("inbox")}
          </Link>)}
        </p>
      )}
      {noted > 0 && (
        <>
          <div className="grid gap-3 sm:grid-cols-3 lg:grid-cols-6">
            <Figure label={tr("In your notes")} value={formatMinutes(noted)} />
            <Figure label={tr("Right client")} value={formatShare(sum((d) => d.right), noted)} note={formatMinutes(sum((d) => d.right))} />
            <Figure label={tr("Wrong client")} value={formatMinutes(sum((d) => d.wrongClient))} />
            <Figure label={tr("No client found")} value={formatMinutes(sum((d) => d.noClient))} />
            <Figure label={tr("Missed")} value={formatMinutes(sum((d) => d.missed))} />
            <Figure label={tr("Not in your notes")} value={formatMinutes(sum((d) => d.extra))} />
          </div>
          <label className="flex items-center gap-2 text-sm">
            <input type="checkbox" checked={all} onChange={(e) => setAll(e.target.checked)} />
            {tr("Also show what was right, or no more than {0} minutes off", slack)}
          </label>
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>{tr("When")}</TableHead>
                <TableHead>{tr("Your notes")}</TableHead>
                <TableHead>{tr("What Midiora suggested")}</TableHead>
                <TableHead>{tr("Difference")}</TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {shown.map((n) => (
                <TableRow key={n.row} className="align-top">
                  <When from={n.startedAt} to={n.endedAt} />
                  <TableCell>
                    {formatMinutes(n.minutes)} {n.client ?? tr("without a client")}
                    {n.what && <span className="block [overflow-wrap:anywhere] text-xs text-muted-foreground">{n.what}</span>}
                  </TableCell>
                  <TableCell className="min-w-56">
                    {n.suggested.length === 0 ? tr("Nothing") : n.suggested.map((p, i) => <Part key={i} part={p} />)}
                  </TableCell>
                  <TableCell>
                    <div className="flex flex-wrap gap-1">
                      {n.wrongClient > 0 && <Badge tone="red">{tr("{0} wrong client", formatMinutes(n.wrongClient))}</Badge>}
                      {n.noClient > 0 && <Badge tone="amber">{tr("{0} no client", formatMinutes(n.noClient))}</Badge>}
                      {n.missed > 0 && <Badge tone="amber">{tr("{0} missed", formatMinutes(n.missed))}</Badge>}
                      {n.right === n.minutes && <Badge tone="green">{tr("Right")}</Badge>}
                    </div>
                  </TableCell>
                </TableRow>
              ))}
              {extra.map((p, i) => (
                <TableRow key={`extra-${i}`} className="align-top">
                  <When from={p.startedAt} to={p.endedAt} />
                  <TableCell>{tr("Nothing")}</TableCell>
                  <TableCell>
                    <Part part={p} />
                  </TableCell>
                  <TableCell>
                    <Badge>{tr("{0} not in your notes", formatMinutes(p.minutes))}</Badge>
                  </TableCell>
                </TableRow>
              ))}
              {shown.length + extra.length === 0 && (
                <TableRow>
                  <TableCell colSpan={4} className="text-center text-muted-foreground">
                    {tr("Everything fits your notes, give or take {0} minutes.", slack)}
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
    if (f && !/\.(csv|xlsx)$/i.test(f.name)) return setFileError(tr("Choose a .csv or .xlsx file."))
    if (f && f.size > maxBytes) return setFileError(tr("The file is larger than 1 MB."))
    setFile(f)
  }

  return (
    <Card>
      <CardHeader>
        <CardTitle>{tr("Compare with your own notes")}</CardTitle>
        <CardDescription>
          {tr("Write down during the day when you started and stopped, and for which client, before you look at the inbox. Leave the client empty for internal work. The comparison looks at what Midiora suggested, not at what you corrected. Midiora only reads the file and keeps nothing of it.")}
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-4">
        <div className="flex flex-wrap items-center gap-3">
          <input
            type="file"
            accept=".csv,.xlsx,text/csv,application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
            onChange={(e) => choose(e.target.files?.[0] ?? null)}
            aria-label={tr("Your notes")}
            className="text-sm"
          />
          <Button disabled={!file || compare.isPending} onClick={() => file && compare.mutate({ data: { file } })}>
            {tr("Compare")}
          </Button>
          <Button variant="link" asChild>
            <a href={getMyNotesTemplateUrl()} download>
              <DownloadIcon /> {tr("Template")}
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
      <PageHeader title={tr("My accuracy")} description={tr("What Midiora suggested, next to what it should have been. Only you can see this page.")} />

      <NotesCard />

      <Card>
        <CardHeader>
          <CardTitle>{tr("What you corrected")}</CardTitle>
          <CardDescription>
            {tr("Suggestions you booked or rejected in your inbox. Older ones disappear with your captured activity.")}
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-4">
          <div className="flex flex-wrap items-end gap-4">
            <Field label={tr("From")}>
              <Input type="date" min="2000-01-01" max={to || today} value={from} onChange={(e) => setFrom(e.target.value)} />
            </Field>
            <Field label={tr("To")}>
              <Input type="date" min={from || "2000-01-01"} max={today} value={to} onChange={(e) => setTo(e.target.value)} />
            </Field>
            <label className="flex items-center gap-2 pb-2 text-sm">
              <input type="checkbox" checked={all} onChange={(e) => setAll(e.target.checked)} />
              {tr("Also show what was right or is still open")}
            </label>
          </div>
          <ErrorText>
            {!complete ? tr("Choose a first and a last day, in that order.") : query.error ? errorMessage(query.error) : null}
          </ErrorText>
          {result && (
            <>
              <p className="text-sm">
                <strong>{formatShare(result.unchanged, result.decided)}</strong> {tr("booked unchanged: {0} of {1} suggestions you decided on.", result.unchanged, result.decided)}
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
                    <TableHead>{tr("When")}</TableHead>
                    <TableHead>{tr("Suggested")}</TableHead>
                    <TableHead>{tr("Booked")}</TableHead>
                    <TableHead>{tr("Result")}</TableHead>
                    <TableHead>{tr("Why it was suggested")}</TableHead>
                  </TableRow>
                </TableHeader>
                <TableBody>
                  {list.visible.map((r) => (
                    <TableRow key={r.suggestionId} className="align-top">
                      <When from={r.startedAt} to={r.endedAt} />
                      <TableCell className="min-w-40">
                        {formatMinutes(r.minutes)} {r.dossier ?? r.client ?? tr("without a client")}
                      </TableCell>
                      <TableCell className="min-w-40">
                        {r.bookedMinutes === null
                          ? "—"
                          : `${formatMinutes(r.bookedMinutes)} ${r.bookedDossier ?? r.bookedClient ?? tr("without a client")}`}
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
                        {result.decided === 0 ? tr("You decided on nothing in this period yet.") : tr("You corrected nothing in this period.")}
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
