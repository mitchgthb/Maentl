import { useEffect, useMemo, useRef, useState } from "react"
import { useQueryClient } from "@tanstack/react-query"
import { Check, ChevronDown, ChevronLeft, ChevronRight, ChevronUp, RefreshCw, Scissors, X } from "lucide-react"
import { useListDossiers } from "@/api/generated/endpoints/dossiers/dossiers"
import { useListServiceTypes } from "@/api/generated/endpoints/service-types/service-types"
import {
  getListMySuggestionsQueryKey,
  useAcceptSuggestion,
  useBuildMySuggestions,
  useListMySuggestions,
  useRejectSuggestion,
  useSplitSuggestion,
} from "@/api/generated/endpoints/suggestions/suggestions"
import { getListMyTimeEntriesQueryKey } from "@/api/generated/endpoints/time-entries/time-entries"
import {
  DossierStatus,
  SuggestionStatus,
  type DossierResponse,
  type ServiceTypeResponse,
  type SuggestionResponse,
} from "@/api/generated/model"
import { Button } from "@/components/ui/button"
import { Card, CardContent } from "@/components/ui/card"
import { Badge, ErrorText, PageHeader, Select } from "@/components/ui/field"
import { Input } from "@/components/ui/input"
import { errorMessage, formatMinutes, formatMoney, isoDate } from "@/lib/forms"
import { useActivityChanged } from "@/lib/liveUpdates"

/** Days are the firm's days (Dutch time), as on the server. */
const timeFormat = new Intl.DateTimeFormat("nl-NL", { timeZone: "Europe/Amsterdam", hour: "2-digit", minute: "2-digit" })
const dayFormat = new Intl.DateTimeFormat("en-GB", { weekday: "long", day: "numeric", month: "long" })

const shiftDay = (day: string, days: number) => {
  const d = new Date(`${day}T12:00:00`)
  d.setDate(d.getDate() + days)
  return isoDate(d)
}

/** Confident enough to confirm in bulk. */
const HIGH = 0.8

const ConfidenceBadge: React.FC<{ s: SuggestionResponse }> = ({ s }) => {
  if (!s.clientId) return <Badge>no client found</Badge>
  if (s.confidence >= HIGH) return <Badge tone="green">sure</Badge>
  if (s.confidence >= 0.5) return <Badge tone="amber">likely</Badge>
  return <Badge tone="red">check this</Badge>
}

interface Choices {
  dossiers: DossierResponse[]
  internal: ServiceTypeResponse[]
}

/** "d:<dossier>" for client work, "i:<category>" for internal time, "" for not chosen yet. */
const WorkForSelect: React.FC<{ s: SuggestionResponse; value: string; onChange: (v: string) => void; choices: Choices }> = ({
  s,
  value,
  onChange,
  choices,
}) => {
  const forClient = choices.dossiers.filter((d) => d.clientId === s.clientId)
  const others = choices.dossiers.filter((d) => d.clientId !== s.clientId)
  return (
    <Select value={value} onChange={(e) => onChange(e.target.value)} aria-label="Book on">
      <option value="">Choose a dossier or internal category…</option>
      {forClient.length > 0 && (
        <optgroup label={`Dossiers of ${s.clientName}`}>
          {forClient.map((d) => (
            <option key={d.id} value={`d:${d.id}`}>
              {d.title}
            </option>
          ))}
        </optgroup>
      )}
      <optgroup label={forClient.length > 0 ? "Other dossiers" : "Client dossiers"}>
        {others.map((d) => (
          <option key={d.id} value={`d:${d.id}`}>
            {d.title}
          </option>
        ))}
      </optgroup>
      <optgroup label="Internal (not billed)">
        {choices.internal.map((t) => (
          <option key={t.id} value={`i:${t.id}`}>
            {t.name}
          </option>
        ))}
      </optgroup>
    </Select>
  )
}

const SuggestionCard: React.FC<{ s: SuggestionResponse; choices: Choices; onChanged: () => Promise<void> }> = ({ s, choices, onChanged }) => {
  const [workFor, setWorkFor] = useState(s.dossierId ? `d:${s.dossierId}` : "")
  const [minutes, setMinutes] = useState(String(s.minutes))
  const [billable, setBillable] = useState(true)
  const [details, setDetails] = useState(false)
  const [splitting, setSplitting] = useState(false)
  const [splitMinutes, setSplitMinutes] = useState(String(Math.floor(s.minutes / 2)))

  const done = { mutation: { onSuccess: onChanged } }
  const accept = useAcceptSuggestion(done)
  const split = useSplitSuggestion(done)
  const reject = useRejectSuggestion(done)
  const busy = accept.isPending || split.isPending || reject.isPending

  const internal = workFor.startsWith("i:")
  const actual = Number(minutes)
  const validMinutes = Number.isInteger(actual) && actual >= 1 && actual <= 1440
  const cut = Number(splitMinutes)
  const validSplit = Number.isInteger(cut) && cut >= 1 && cut < s.minutes

  const save = (confirm: boolean) =>
    accept.mutate({
      id: s.id,
      data: {
        dossierId: workFor.startsWith("d:") ? workFor.slice(2) : null,
        serviceTypeId: internal ? workFor.slice(2) : null,
        actualMinutes: actual,
        isBillable: internal ? false : billable,
        confirm,
      },
    })

  const error = accept.error ?? split.error ?? reject.error

  return (
    <Card className="mb-3">
      <CardContent className="grid gap-3 pt-4">
        <div className="flex flex-wrap items-center gap-3">
          <span className="font-mono text-sm">
            {timeFormat.format(new Date(s.startedAt))}–{timeFormat.format(new Date(s.endedAt))}
          </span>
          <span className="font-semibold">{formatMinutes(s.minutes)}</span>
          <span>{s.clientName ?? "Not attributed"}</span>
          <ConfidenceBadge s={s} />
          {s.editedByUser && <Badge tone="blue">split</Badge>}
          {s.suggestedCharge !== null && <span className="text-sm text-muted-foreground">{formatMoney(s.suggestedCharge)}</span>}
        </div>
        <p className="text-sm text-muted-foreground">{s.reason}</p>

        <div className="grid items-center gap-2 md:grid-cols-[1fr_auto_auto]">
          <WorkForSelect s={s} value={workFor} onChange={setWorkFor} choices={choices} />
          <div className="flex items-center gap-1">
            <Input
              type="number"
              min={1}
              max={1440}
              value={minutes}
              onChange={(e) => setMinutes(e.target.value)}
              className="w-24"
              aria-label="Minutes"
            />
            <span className="text-sm">min</span>
          </div>
          <label className="flex items-center gap-2 text-sm">
            <input type="checkbox" checked={!internal && billable} disabled={internal} onChange={(e) => setBillable(e.target.checked)} />
            Billable
          </label>
        </div>

        <div className="flex flex-wrap items-center gap-2">
          <Button size="sm" disabled={busy || !validMinutes || workFor === ""} onClick={() => save(true)}>
            <Check /> Confirm
          </Button>
          <Button size="sm" variant="outline" disabled={busy || !validMinutes} onClick={() => save(false)}>
            Save as draft
          </Button>
          {s.minutes > 1 && (
            <Button size="sm" variant="outline" disabled={busy} onClick={() => setSplitting((v) => !v)}>
              <Scissors /> Split
            </Button>
          )}
          <Button size="sm" variant="ghost" disabled={busy} onClick={() => reject.mutate({ id: s.id })}>
            <X /> Not work
          </Button>
          {s.activities.length > 0 && (
            <Button size="sm" variant="ghost" className="ml-auto" onClick={() => setDetails((v) => !v)}>
              {details ? <ChevronUp /> : <ChevronDown />} What you worked on
            </Button>
          )}
        </div>

        {splitting && (
          <form
            className="flex flex-wrap items-center gap-2 text-sm"
            onSubmit={(e) => {
              e.preventDefault()
              if (validSplit) split.mutate({ id: s.id, data: { minutes: cut } })
            }}
          >
            Split off
            <Input type="number" min={1} max={s.minutes - 1} value={splitMinutes} onChange={(e) => setSplitMinutes(e.target.value)} className="w-24" />
            of {s.minutes} minutes into a separate suggestion
            <Button type="submit" size="sm" disabled={!validSplit || busy}>
              Split
            </Button>
          </form>
        )}

        {details && (
          <ul className="grid gap-1 rounded-md bg-gray-50 p-3 text-sm">
            {s.activities.map((a, i) => (
              <li key={i} className="flex gap-3">
                <span className="w-12 shrink-0 text-right">{a.minutes > 0 ? formatMinutes(a.minutes) : "<1m"}</span>
                <span className="w-20 shrink-0 text-muted-foreground">{a.app ?? a.source}</span>
                <span className="truncate" title={a.reference ?? undefined}>
                  {a.title ?? a.reference ?? "—"}
                </span>
              </li>
            ))}
          </ul>
        )}
        <ErrorText>{error ? errorMessage(error) : null}</ErrorText>
      </CardContent>
    </Card>
  )
}

/**
 * The timesheet inbox: the day's captured work as suggestions, each with its client, dossier and
 * the reason. Nothing is booked until the user confirms it ("suggest, never submit").
 */
const InboxView: React.FC = () => {
  const queryClient = useQueryClient()
  const [day, setDay] = useState(() => isoDate(new Date()))
  const today = isoDate(new Date())

  const dossiers = useListDossiers()
  const services = useListServiceTypes()
  const choices = useMemo<Choices>(
    () => ({
      dossiers: (dossiers.data?.data ?? []).filter((d) => d.status !== DossierStatus.Filed && d.status !== DossierStatus.Closed),
      internal: (services.data?.data ?? []).filter((t) => t.isInternal),
    }),
    [dossiers.data, services.data],
  )

  const list = useListMySuggestions({ day })
  const build = useBuildMySuggestions()
  const bulk = useAcceptSuggestion()

  const refresh = async () => {
    await queryClient.invalidateQueries({ queryKey: getListMySuggestionsQueryKey({ day }) })
    await queryClient.invalidateQueries({ queryKey: getListMyTimeEntriesQueryKey() })
  }

  // Opening a day turns its newest activity into suggestions first.
  const { mutate: buildDay } = build
  useEffect(() => {
    buildDay({ params: { day } }, { onSuccess: () => queryClient.invalidateQueries({ queryKey: getListMySuggestionsQueryKey({ day }) }) })
  }, [day, buildDay, queryClient])

  // New activity for the day on screen: rebuild once things are quiet for a moment (a device sends in bursts).
  // Suggestions that did not change keep their place, so nothing jumps while you are deciding on one.
  const pending = useRef<number | undefined>(undefined)
  const live = useActivityChanged((event) => {
    if (!event.days.includes(day)) return
    window.clearTimeout(pending.current)
    pending.current = window.setTimeout(
      () => buildDay({ params: { day } }, { onSuccess: () => queryClient.invalidateQueries({ queryKey: getListMySuggestionsQueryKey({ day }) }) }),
      5_000,
    )
  })
  useEffect(() => () => window.clearTimeout(pending.current), [])

  const all = list.data?.data ?? []
  const open = all.filter((s) => s.status === SuggestionStatus.Open)
  const decided = all.filter((s) => s.status !== SuggestionStatus.Open)
  const sure = open.filter((s) => s.confidence >= HIGH && s.dossierId)
  const booked = decided.filter((s) => s.status === SuggestionStatus.Accepted).reduce((sum, s) => sum + s.minutes, 0)

  const confirmSure = async () => {
    for (const s of sure) await bulk.mutateAsync({ id: s.id, data: { dossierId: s.dossierId, confirm: true, isBillable: true } })
    await refresh()
  }

  return (
    <div>
      <PageHeader title="Inbox" description="Your captured work as suggested time. Nothing is booked until you confirm it.">
        {live && (
          <span className="flex items-center gap-1 self-center text-xs text-muted-foreground" title="New activity appears here by itself">
            <span className="h-2 w-2 rounded-full bg-green-500" /> live
          </span>
        )}
        <Button variant="outline" disabled={build.isPending} onClick={() => build.mutate({ params: { day } }, { onSuccess: refresh })}>
          <RefreshCw className={build.isPending ? "animate-spin" : undefined} /> Refresh
        </Button>
      </PageHeader>

      <div className="mb-4 flex flex-wrap items-center gap-2">
        <Button variant="outline" size="sm" aria-label="Previous day" onClick={() => setDay(shiftDay(day, -1))}>
          <ChevronLeft />
        </Button>
        <Input type="date" value={day} max={today} onChange={(e) => e.target.value && setDay(e.target.value)} className="w-44" />
        <Button variant="outline" size="sm" aria-label="Next day" disabled={day >= today} onClick={() => setDay(shiftDay(day, 1))}>
          <ChevronRight />
        </Button>
        <span className="font-medium">{dayFormat.format(new Date(`${day}T12:00:00`))}</span>
        <span className="text-sm text-muted-foreground">
          · {open.length} to review ({formatMinutes(open.reduce((sum, s) => sum + s.minutes, 0))}) · {formatMinutes(booked)} booked
        </span>
        {sure.length > 0 && (
          <Button size="sm" className="ml-auto" disabled={bulk.isPending} onClick={confirmSure}>
            <Check /> Confirm {sure.length} sure {sure.length === 1 ? "suggestion" : "suggestions"}
          </Button>
        )}
      </div>

      <ErrorText>
        {list.error ? errorMessage(list.error) : build.error ? errorMessage(build.error) : bulk.error ? errorMessage(bulk.error) : null}
      </ErrorText>

      {open.map((s) => (
        <SuggestionCard key={s.id} s={s} choices={choices} onChanged={refresh} />
      ))}
      {!list.isPending && !build.isPending && open.length === 0 && (
        <p className="rounded-md border border-dashed p-6 text-center text-sm text-muted-foreground">
          Nothing to review for this day. Suggestions come from the desktop app and browser extension (see Devices).
        </p>
      )}

      {decided.length > 0 && (
        <>
          <h2 className="mb-2 mt-8 text-lg font-semibold">Done</h2>
          <ul className="grid gap-1 text-sm">
            {decided.map((s) => (
              <li key={s.id} className="flex gap-3 text-muted-foreground">
                <span className="font-mono">
                  {timeFormat.format(new Date(s.startedAt))}–{timeFormat.format(new Date(s.endedAt))}
                </span>
                <span className="w-16">{formatMinutes(s.minutes)}</span>
                <span>{s.clientName ?? "Not attributed"}</span>
                <Badge tone={s.status === SuggestionStatus.Accepted ? "green" : "neutral"}>
                  {s.status === SuggestionStatus.Accepted ? "booked" : "not work"}
                </Badge>
              </li>
            ))}
          </ul>
        </>
      )}
    </div>
  )
}

export default InboxView
