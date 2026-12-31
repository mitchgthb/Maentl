import { useEffect, useRef, useState } from "react"
import { useQueryClient } from "@tanstack/react-query"
import { Link } from "react-router"
import { Check, ChevronDown, ChevronLeft, ChevronRight, ChevronUp, RefreshCw, X } from "lucide-react"
import { ScissorsIcon } from "@/components/icons"
import {
  getListMySuggestionsQueryKey,
  useAcceptSuggestion,
  useBuildMySuggestions,
  useListMySuggestions,
  useRejectSuggestion,
  useSplitSuggestion,
} from "@/api/generated/endpoints/suggestions/suggestions"
import { MicrosoftRead, ChargeBasis, SuggestionStatus, type SuggestionResponse } from "@/api/generated/model"
import FirstDay from "@/components/FirstDay"
import WeekStrip from "@/components/WeekStrip"
import WorkIcon from "@/components/WorkIcon"
import WrongSuggestion from "@/components/WrongSuggestion"
import { Button } from "@/components/ui/button"
import { ShowMore } from "@/components/ui/show-more"
import { useShowMore } from "@/lib/showMore"
import { Card, CardContent } from "@/components/ui/card"
import { Combobox } from "@/components/ui/combobox"
import { Badge, ErrorText, PageHeader } from "@/components/ui/field"
import { Input } from "@/components/ui/input"
import { addDays, errorMessage, formatMinutes, formatMoney, isoDate } from "@/lib/forms"
import { refreshTime } from "@/lib/timeQueries"
import { constrain, rules } from "@/lib/inputRules"
import { useActivityChanged } from "@/lib/liveUpdates"
import { useWorkChoices } from "@/lib/workChoices"
import { locale, reasonFromServer, recordedTitle, tr } from "@/lib/i18n"
import { trNodes } from "@/lib/trNodes"

/** Days are the firm's days (Dutch time), as on the server. */
const timeFormat = new Intl.DateTimeFormat("nl-NL", { timeZone: "Europe/Amsterdam", hour: "2-digit", minute: "2-digit" })
const dayFormat = new Intl.DateTimeFormat(locale, { weekday: "long", day: "numeric", month: "long" })

/** Confident enough to confirm in bulk. */
const HIGH = 0.8

/** Green: nothing to do. Amber: needs you. Red is kept for what was returned or went wrong. */
const ConfidenceBadge: React.FC<{ s: SuggestionResponse }> = ({ s }) => {
  if (!s.clientId) return <Badge tone="amber">{tr("no client found")}</Badge>
  if (s.confidence >= HIGH) return <Badge tone="green">{tr("sure")}</Badge>
  if (s.confidence >= 0.5) return <Badge tone="blue">{tr("likely")}</Badge>
  return <Badge tone="amber">{tr("check this")}</Badge>
}

/** "d:<dossier>" for client work, "i:<category>" for internal time, "" for not chosen yet. */
const WorkForSelect: React.FC<{ s: SuggestionResponse; value: string; onChange: (v: string) => void }> = ({ s, value, onChange }) => {
  const work = useWorkChoices({ clientId: s.clientId, clientName: s.clientName, openOnly: true })
  return (
    <Combobox
      aria-label={tr("Book on")}
      value={value}
      onChange={onChange}
      options={work.options}
      onSearch={work.onSearch}
      loading={work.loading}
      valueLabel={s.dossierTitle}
      placeholder={tr("Type a client, number, service or year…")}
      emptyLabel={tr("Choose a dossier or internal category…")}
    />
  )
}

const SuggestionCard: React.FC<{ s: SuggestionResponse; onChanged: () => Promise<void> }> = ({ s, onChanged }) => {
  // What the person chose, or else what is suggested now: a split or new activity changes the suggestion under this card.
  const [picked, setPicked] = useState<string | null>(null)
  const workFor = picked ?? (s.dossierId ? `d:${s.dossierId}` : "")
  const [typed, setTyped] = useState({ of: s.minutes, minutes: String(s.minutes) })
  const minutes = typed.of === s.minutes ? typed.minutes : String(s.minutes)
  const [billable, setBillable] = useState(true)
  const [details, setDetails] = useState(false)
  const [splitting, setSplitting] = useState(false)
  const [splitMinutes, setSplitMinutes] = useState("")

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
          <WorkIcon activities={s.activities} />
          <span className="font-semibold">{s.clientName ?? tr("Not attributed")}</span>
          <span className="text-sm text-muted-foreground tabular-nums">
            {timeFormat.format(new Date(s.startedAt))}–{timeFormat.format(new Date(s.endedAt))}
          </span>
          <span className="font-semibold">{formatMinutes(s.minutes)}</span>
          <ConfidenceBadge s={s} />
          {s.editedByUser && <Badge>{tr("split")}</Badge>}
          {s.suggestedCharge !== null && <span className="text-sm text-muted-foreground">{s.chargeBasis === ChargeBasis.Included ? tr("included") : formatMoney(s.suggestedCharge)}</span>}
        </div>
        <p className="text-sm text-muted-foreground">{reasonFromServer(s.reason)}</p>

        <div className="grid items-center gap-2 md:grid-cols-[1fr_auto_auto]">
          <WorkForSelect s={s} value={workFor} onChange={setPicked} />
          <div className="flex items-center gap-1">
            <Input
              {...constrain({ value: minutes, onChange: (e) => setTyped({ of: s.minutes, minutes: e.target.value }) }, rules.digits(4))}
              className="w-24"
              aria-label={tr("Minutes")}
            />
            <span className="text-sm">{tr("min")}</span>
          </div>
          <label className="flex items-center gap-2 text-sm">
            <input type="checkbox" checked={!internal && billable} disabled={internal} onChange={(e) => setBillable(e.target.checked)} />
            {tr("Billable")}
          </label>
        </div>

        <div className="flex flex-wrap items-center gap-2">
          <Button size="sm" disabled={busy || !validMinutes || workFor === ""} onClick={() => save(true)}>
            <Check /> {tr("Confirm")}
          </Button>
          <Button size="sm" variant="outline" disabled={busy || !validMinutes} onClick={() => save(false)}>
            {tr("Save as draft")}
          </Button>
          {s.minutes > 1 && (
            <Button size="sm" variant="ghost" disabled={busy} onClick={() => {
                setSplitMinutes(String(Math.floor(s.minutes / 2)))
                setSplitting((v) => !v)
              }}>
              <ScissorsIcon /> {tr("Split")}
            </Button>
          )}
          <Button size="sm" variant="ghost" disabled={busy} onClick={() => reject.mutate({ id: s.id })}>
            <X /> {tr("Not work")}
          </Button>
          <WrongSuggestion id={s.id} />
          {s.activities.length > 0 && (
            <Button size="sm" variant="ghost" className="ml-auto" onClick={() => setDetails((v) => !v)}>
              {details ? <ChevronUp /> : <ChevronDown />} {tr("What you worked on")}
            </Button>
          )}
        </div>

        {splitting && (
          <form
            className="flex flex-wrap items-center gap-2 text-sm"
            onSubmit={(e) => {
              e.preventDefault()
              if (validSplit) split.mutate({ id: s.id, data: { minutes: cut } }, { onSuccess: () => setSplitting(false) })
            }}
          >
            {trNodes("Split off{0}of {1} minutes into a separate suggestion", <Input
              {...constrain({ value: splitMinutes, onChange: (e) => setSplitMinutes(e.target.value) }, rules.digits(4))}
              className="w-24"
              aria-label={tr("Minutes to split off")}
            />, s.minutes)}
            <Button type="submit" size="sm" disabled={!validSplit || busy}>
              {tr("Split")}
            </Button>
          </form>
        )}

        {details && (
          <ul className="grid gap-1 rounded-md bg-gray-50 p-3 text-sm">
            {s.activities.map((a, i) => (
              <li key={i} className="flex gap-3">
                <span className="w-12 shrink-0 text-right">{a.minutes > 0 ? formatMinutes(a.minutes) : "<1m"}</span>
                <span className="w-20 shrink-0 text-muted-foreground">{a.app ?? tr(a.source)}</span>
                <span className="truncate" title={a.reference ?? undefined}>
                  {recordedTitle(a.title) ?? a.reference ?? "—"}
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

  const list = useListMySuggestions({ day })
  const build = useBuildMySuggestions()
  const bulk = useAcceptSuggestion()

  const refresh = async () => {
    await queryClient.invalidateQueries({ queryKey: getListMySuggestionsQueryKey({ day }) })
    await refreshTime(queryClient)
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

  const read = build.data?.data
  const missing = [read?.calendar === MicrosoftRead.Unavailable && tr("meetings"), read?.mail === MicrosoftRead.Unavailable && tr("sent mail")].filter(Boolean)
  const all = list.data?.data ?? []
  const open = all.filter((s) => s.status === SuggestionStatus.Open)
  const decided = all.filter((s) => s.status !== SuggestionStatus.Open)
  const done = useShowMore(decided, day, 10)
  const sure = open.filter((s) => s.confidence >= HIGH && s.dossierId)
  const booked = decided.filter((s) => s.status === SuggestionStatus.Accepted).reduce((sum, s) => sum + s.minutes, 0)

  const confirmSure = async () => {
    for (const s of sure) await bulk.mutateAsync({ id: s.id, data: { dossierId: s.dossierId, confirm: true, isBillable: true } })
    await refresh()
  }

  return (
    <div>
      <PageHeader title={tr("Inbox")} description={tr("Your captured work as suggested time. Nothing is booked until you confirm it.")}>
        <Link to="/account/data" className="self-center text-sm text-muted-foreground underline">
          {tr("My data and privacy")}
        </Link>
        {live && (
          <span className="flex items-center gap-1 self-center text-xs text-muted-foreground" title={tr("New activity appears here by itself")}>
            <span className="h-2 w-2 rounded-full bg-green-500" /> {tr("live")}
          </span>
        )}
        <Button variant="outline" disabled={build.isPending} onClick={() => build.mutate({ params: { day } }, { onSuccess: refresh })}>
          <RefreshCw className={build.isPending ? "animate-spin" : undefined} /> {tr("Refresh")}
        </Button>
      </PageHeader>

      <FirstDay />

      <WeekStrip day={day} from={day} to={day} onDay={setDay} onWeek={setDay} />

      <div className="mb-4 flex flex-wrap items-center gap-2">
        <Button variant="outline" size="sm" aria-label={tr("Previous day")} onClick={() => setDay(addDays(day, -1))}>
          <ChevronLeft />
        </Button>
        <Input type="date" aria-label={tr("Day")} value={day} min="2000-01-01" max={today} onChange={(e) => e.target.value && setDay(e.target.value)} className="w-44" />
        <Button variant="outline" size="sm" aria-label={tr("Next day")} disabled={day >= today} onClick={() => setDay(addDays(day, 1))}>
          <ChevronRight />
        </Button>
        <span className="font-medium">{dayFormat.format(new Date(`${day}T12:00:00`))}</span>
        <span className="text-sm text-muted-foreground">
          {tr("· {0} to review ({1}) · {2} booked", open.length, formatMinutes(open.reduce((sum, s) => sum + s.minutes, 0)), formatMinutes(booked))}
        </span>
        {sure.length > 0 && (
          <Button size="sm" className="ml-auto" disabled={bulk.isPending} onClick={confirmSure}>
            <Check /> {tr("Confirm {0} sure {1}", sure.length, sure.length === 1 ? tr("suggestion") : tr("suggestions"))}
          </Button>
        )}
      </div>

      <ErrorText>
        {list.error ? errorMessage(list.error) : build.error ? errorMessage(build.error) : bulk.error ? errorMessage(bulk.error) : null}
      </ErrorText>

      {missing.length > 0 && (
        <p className="mb-3 text-sm text-amber-700">
          {tr("Microsoft 365 could not be read just now, so {0} may be missing. Refresh to try again.", missing.join(tr(" and ")))}
        </p>
      )}
      {read?.calendar === MicrosoftRead.ReconnectNeeded && (
        <p className="mb-3 text-sm text-amber-700">
          {tr("Your meetings and sent mail are missing: Microsoft 365 needs you to")}{" "}
          <Link to="/account/data" className="underline">
            {tr("connect again")}
          </Link>
          .
        </p>
      )}

      {open.map((s) => (
        <SuggestionCard key={s.id} s={s} onChanged={refresh} />
      ))}
      {!list.isPending && !build.isPending && open.length === 0 && (
        <p className="rounded-lg border border-dashed border-input bg-card p-6 text-center text-sm text-muted-foreground">
          {trNodes("Nothing to review for this day. Suggestions come from the desktop app, the browser extension (see {0}) and your calendar and sent mail (see", <Link to="/account/devices" className="underline">
            {tr("My devices")}
          </Link>)}{" "}
          <Link to="/account/data" className="underline">
            {tr("My data")}
          </Link>
          ).
        </p>
      )}

      {decided.length > 0 && (
        <>
          <h2 className="mb-2 mt-8 text-lg font-semibold">{tr("Done")}</h2>
          <ul className="grid gap-1 text-sm">
            {done.visible.map((s) => (
              <li key={s.id} className="flex gap-3 text-muted-foreground">
                <span className="tabular-nums">
                  {timeFormat.format(new Date(s.startedAt))}–{timeFormat.format(new Date(s.endedAt))}
                </span>
                <span className="w-16">{formatMinutes(s.minutes)}</span>
                <span>{s.clientName ?? tr("Not attributed")}</span>
                <Badge tone={s.status === SuggestionStatus.Accepted ? "green" : "neutral"}>
                  {s.status === SuggestionStatus.Accepted ? tr("booked") : tr("not work")}
                </Badge>
              </li>
            ))}
          </ul>
          <ShowMore list={done} />
        </>
      )}
    </div>
  )
}

export default InboxView
