import { useState } from "react"
import { useSearchParams } from "react-router"
import { useQueryClient } from "@tanstack/react-query"
import { Undo2 } from "lucide-react"
import { StampIcon } from "@/components/icons"
import {
  useApproveTimeEntries,
  useListFirmTimeEntries,
  useListTimeColleagues,
  useReturnTimeEntries,
} from "@/api/generated/endpoints/time-entries/time-entries"
import { TimeEntryStatus } from "@/api/generated/model"
import { Button } from "@/components/ui/button"
import { ShowMore } from "@/components/ui/show-more"
import { useShowMore } from "@/lib/showMore"
import { Combobox } from "@/components/ui/combobox"
import { ErrorText, Field, PageHeader, Textarea } from "@/components/ui/field"
import { Input } from "@/components/ui/input"
import { useAuth } from "@/context/AuthContext"
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table"
import { errorMessage, formatMinutes, formatMoney, isoDate, monthStart } from "@/lib/forms"
import { constrain, rules } from "@/lib/inputRules"
import { refreshTime } from "@/lib/timeQueries"
import { TimeHistory, TimeStatusBadge } from "@/pages/timeStatus"
import { tr } from "@/lib/i18n"

/** What the API takes in one decision. */
const maxAtOnce = 500

const isDay = (value: string | null): value is string => /^\d{4}-\d{2}-\d{2}$/.test(value ?? "")

/** Confirmed time of the teams you lead, or of the firm for partners. The server decides who you see and may approve. */
const ApprovalsView: React.FC = () => {
  const queryClient = useQueryClient()
  // Team week links here with a person and a week.
  const { user } = useAuth()
  const [link] = useSearchParams()
  const [from, setFrom] = useState(() => (isDay(link.get("from")) ? link.get("from")! : monthStart(-1)))
  const [to, setTo] = useState(() => (isDay(link.get("to")) ? link.get("to")! : isoDate(new Date())))
  const [userId, setUserId] = useState(() => link.get("user") ?? "")
  const [onlyOpen, setOnlyOpen] = useState(true)
  const [picked, setPicked] = useState<ReadonlySet<string>>(new Set())
  /** The text of the note while one is being written. */
  const [note, setNote] = useState<string | null>(null)

  const complete = from !== "" && to !== "" && from <= to
  const users = useListTimeColleagues()
  const entries = useListFirmTimeEntries({ from, to, userId: userId || undefined }, { query: { enabled: complete } })
  const done = {
    mutation: {
      onSuccess: () => {
        setPicked(new Set())
        setNote(null)
      },
      onSettled: () => refreshTime(queryClient), // also after a refusal: the list was out of date
    },
  }
  const approve = useApproveTimeEntries(done)
  const giveBack = useReturnTimeEntries(done)
  const busy = approve.isPending || giveBack.isPending

  const names = new Map(users.data?.data.map((u) => [u.id, u.displayName]))
  const rows = (entries.data?.data ?? []).filter((e) => !onlyOpen || e.status === TimeEntryStatus.Confirmed)
  const shown = useShowMore(rows, `${from} ${to} ${userId} ${onlyOpen}`)
  // Only what is on the screen: neither a filter nor a long list leaves something selected out of sight.
  const open = shown.visible.filter((e) => e.canApprove)
  const chosen = open.filter((e) => picked.has(e.id))
  const ids = chosen.map((e) => e.id)
  const tooMany = ids.length > maxAtOnce
  /** Only the firm's single partner gets to approve these, when the firm allows it. */
  const ownChosen = chosen.filter((e) => e.userId === user?.id).length

  const toggle = (id: string, on: boolean) => {
    const next = new Set(picked)
    if (on) next.add(id)
    else next.delete(id)
    setPicked(next)
  }

  const sendBack = (e: React.FormEvent) => {
    e.preventDefault()
    const text = (note ?? "").trim()
    if (text) giveBack.mutate({ data: { ids, note: text } })
  }

  const error = entries.error ?? users.error ?? approve.error ?? giveBack.error

  return (
    <div>
      <PageHeader
        title={tr("Approvals")}
        description={tr("Confirmed time of the people you lead. Partners see the whole firm, and approve leads and partners.")}
      />

      <div className="mb-4 flex flex-wrap items-end gap-4">
        <Field label={tr("From")}>
          <Input type="date" min="2000-01-01" max={to} value={from} onChange={(e) => setFrom(e.target.value)} />
        </Field>
        <Field label={tr("To")}>
          <Input type="date" min={from} max="2100-12-31" value={to} onChange={(e) => setTo(e.target.value)} />
        </Field>
        <Field label={tr("Colleague")}>
          <Combobox
            aria-label={tr("Colleague")}
            className="w-64"
            value={userId}
            onChange={setUserId}
            options={(users.data?.data ?? []).map((u) => ({ value: u.id, label: u.displayName }))}
            placeholder={tr("Type a name…")}
            emptyLabel={tr("Everyone")}
          />
        </Field>
        <label className="flex items-center gap-2 pb-2 text-sm">
          <input type="checkbox" checked={onlyOpen} onChange={(e) => setOnlyOpen(e.target.checked)} />
          {tr("Only waiting for approval")}
        </label>
      </div>

      <div className="mb-2 flex flex-wrap items-center gap-2">
        <Button disabled={busy || ids.length === 0 || tooMany} onClick={() => approve.mutate({ data: { ids } })}>
          <StampIcon /> {tr("Approve selected")}
        </Button>
        <Button variant="outline" disabled={busy || ids.length === 0 || tooMany} onClick={() => setNote(note ?? "")}>
          <Undo2 /> {tr("Return with note…")}
        </Button>
        <p className="text-sm text-muted-foreground" aria-live="polite">
          {tooMany
            ? tr("Select at most {0} entries at a time.", maxAtOnce)
            : tr("{0} of {1} selected · {2}", ids.length, open.length, formatMinutes(chosen.reduce((sum, e) => sum + e.actualMinutes, 0)))}
        </p>
      </div>

      {ownChosen > 0 && (
        <p className="mb-2 text-sm text-amber-800">
          {tr("{0} your own. Nobody else checks them; the audit log says so.", ownChosen === 1 ? tr("1 selected entry is") : tr("{0} selected entries are", ownChosen))}
        </p>
      )}

      {note !== null && ids.length > 0 && (
        <form onSubmit={sendBack} className="mb-4 max-w-2xl space-y-2 rounded-md border p-4">
          <Field label={tr("What should be different? ({0} {1})", ids.length, ids.length === 1 ? tr("entry") : tr("entries"))}>
            <Textarea
              autoFocus
              required
              {...constrain({ value: note, onChange: (e) => setNote(e.target.value) }, rules.lines(500))}
            />
          </Field>
          <p className="text-xs text-muted-foreground">
            {tr("The entry goes back to its owner, who reads this note and corrects it. Nobody changes someone else's time.")}
          </p>
          <div className="flex gap-2">
            <Button type="submit" disabled={busy || note.trim() === ""}>
              {tr("Return")}
            </Button>
            <Button type="button" variant="outline" onClick={() => setNote(null)}>
              {tr("Cancel")}
            </Button>
          </div>
        </form>
      )}

      <ErrorText>{!complete ? tr("Choose a first and a last day, in that order.") : error ? errorMessage(error) : null}</ErrorText>
      <Table>
        <TableHeader>
          <TableRow>
            <TableHead className="w-10">
              <input
                type="checkbox"
                aria-label={tr("Select everything on the screen that you may approve")}
                title={tr("Selects what is on the screen")}
                disabled={open.length === 0}
                checked={open.length > 0 && chosen.length === open.length}
                onChange={(e) => setPicked(e.target.checked ? new Set(open.map((o) => o.id)) : new Set())}
              />
            </TableHead>
            <TableHead>{tr("Colleague")}</TableHead>
            <TableHead>{tr("Date")}</TableHead>
            <TableHead>{tr("Work")}</TableHead>
            <TableHead className="text-right">{tr("Time")}</TableHead>
            <TableHead className="text-right">{tr("Amount")}</TableHead>
            <TableHead>{tr("Status")}</TableHead>
          </TableRow>
        </TableHeader>
        <TableBody>
          {shown.visible.map((e) => {
            const name = names.get(e.userId) ?? "—"
            return (
              <TableRow key={e.id}>
                <TableCell>
                  {e.canApprove && (
                    <input
                      type="checkbox"
                      aria-label={tr("Select {0}, {1}, {2}", name, e.workDate, formatMinutes(e.actualMinutes))}
                      checked={picked.has(e.id)}
                      onChange={(event) => toggle(e.id, event.target.checked)}
                    />
                  )}
                </TableCell>
                <TableCell>{name}</TableCell>
                <TableCell className="whitespace-nowrap">{e.workDate}</TableCell>
                <TableCell>
                  {e.dossierTitle ?? tr("{0} (internal)", e.serviceTypeName ?? tr("Internal"))}
                  {e.description && <p className="text-xs text-muted-foreground">{e.description}</p>}
                </TableCell>
                <TableCell className="whitespace-nowrap text-right tabular-nums">{formatMinutes(e.actualMinutes)}</TableCell>
                <TableCell className="whitespace-nowrap text-right tabular-nums">
                  {e.isBillable ? formatMoney(e.chargedAmount) : tr("not billable")}
                  {e.isBillable && e.feeAlreadyCharged && <span className="block text-xs text-muted-foreground">{tr("fee already charged on this dossier")}</span>}
                </TableCell>
                <TableCell>
                  <TimeStatusBadge status={e.status} />
                  <TimeHistory entry={e} />
                </TableCell>
              </TableRow>
            )
          })}
          {entries.data && rows.length === 0 && (
            <TableRow>
              <TableCell colSpan={7} className="text-center text-muted-foreground">
                {onlyOpen ? tr("Nothing to approve in this period.") : tr("No confirmed time in this period.")}
              </TableCell>
            </TableRow>
          )}
        </TableBody>
      </Table>
      <ShowMore list={shown} serverMax={5000} />
    </div>
  )
}

export default ApprovalsView
