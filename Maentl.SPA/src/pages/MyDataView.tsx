import type React from "react"
import { useState } from "react"
import { Link } from "react-router"
import { useQueryClient } from "@tanstack/react-query"
import { ChevronLeft, ChevronRight, Pause, Play, Trash2 } from "lucide-react"
import {
  useDeleteMyActivities,
  useDeleteMyActivity,
  useListMyActivities,
} from "@/api/generated/endpoints/activities/activities"
import { useGetFirmSettings } from "@/api/generated/endpoints/firm-settings/firm-settings"
import { useForgetWhatMyInboxLearned, useListMyTimeDecisions, usePauseMyCapture, useResumeMyCapture } from "@/api/generated/endpoints/my-data/my-data"
import type { ActivityResponse, CapturePauseResponse, MyDataResponse } from "@/api/generated/model"
import { Button } from "@/components/ui/button"
import { ShowMore } from "@/components/ui/show-more"
import { useShowMore } from "@/lib/showMore"
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card"
import { ErrorText, PageHeader } from "@/components/ui/field"
import { Input } from "@/components/ui/input"
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table"
import Microsoft365Card from "@/components/Microsoft365Card"
import { useAuth } from "@/context/AuthContext"
import { addDays, errorMessage, formatDay, formatTime, isoDate } from "@/lib/forms"
import { refreshMyData, useMyData } from "@/lib/myData"
import { can } from "@/lib/roles"
import { TimeStatusBadge } from "@/pages/timeStatus"

const clock = (value: string) => new Intl.DateTimeFormat("nl-NL", { hour: "2-digit", minute: "2-digit" }).format(new Date(value))

const PauseCard: React.FC<{ pause: CapturePauseResponse }> = ({ pause }) => {
  const queryClient = useQueryClient()
  const done = { mutation: { onSuccess: () => refreshMyData(queryClient) } }
  const start = usePauseMyCapture(done)
  const resume = useResumeMyCapture(done)
  const busy = start.isPending || resume.isPending
  const error = start.error ?? resume.error

  return (
    <Card>
      <CardHeader>
        <CardTitle>{pause.paused ? "Recording is paused" : "Pause recording"}</CardTitle>
        <CardDescription>
          {pause.paused
            ? `On all your devices, ${pause.until ? `until ${formatTime(pause.until)}` : "until you resume"}. Nothing from this time is kept.`
            : "Stops all your devices within a minute. Nothing from a pause is kept, and nobody can see that you paused."}
        </CardDescription>
      </CardHeader>
      <CardContent className="flex flex-wrap gap-2">
        {pause.paused ? (
          <Button disabled={busy} onClick={() => resume.mutate()}>
            <Play /> Resume
          </Button>
        ) : (
          <>
            {[15, 60].map((minutes) => (
              <Button key={minutes} variant="outline" disabled={busy} onClick={() => start.mutate({ data: { minutes } })}>
                <Pause /> {minutes === 60 ? "1 hour" : `${minutes} minutes`}
              </Button>
            ))}
            <Button variant="outline" disabled={busy} onClick={() => start.mutate({ data: {} })}>
              <Pause /> Until I resume
            </Button>
          </>
        )}
        <ErrorText>{error ? errorMessage(error) : null}</ErrorText>
      </CardContent>
    </Card>
  )
}

/** Everything captured on one day, exactly as it is stored. */
const Captured: React.FC<{ data: MyDataResponse }> = ({ data }) => {
  const queryClient = useQueryClient()
  const [today] = useState(() => isoDate(new Date()))
  const [day, setDay] = useState(today)
  const period = { from: new Date(`${day}T00:00:00`).toISOString(), to: new Date(`${addDays(day, 1)}T00:00:00`).toISOString() }
  const list = useListMyActivities(period)
  const done = { mutation: { onSettled: () => refreshMyData(queryClient) } }
  const remove = useDeleteMyActivity(done)
  const removeAll = useDeleteMyActivities(done)
  const busy = remove.isPending || removeAll.isPending
  const blocks = [...(list.data?.data ?? [])].reverse() // newest first
  const shown = useShowMore(blocks, day)
  const error = list.error ?? remove.error ?? removeAll.error

  const confirmOne = (a: ActivityResponse) => {
    if (window.confirm(`Delete "${a.title ?? a.app ?? "this block"}" of ${clock(a.startedAt)}? This cannot be undone.`)) remove.mutate({ id: a.id })
  }
  const confirmDay = () => {
    if (window.confirm(`Delete everything captured on ${formatDay(day)} (${blocks.length} blocks)? This cannot be undone. Time you already booked stays.`))
      removeAll.mutate({ params: period })
  }

  return (
    <section className="mt-8">
      <h2 className="text-lg font-semibold">What was captured</h2>
      <p className="mb-4 text-sm text-muted-foreground">
        Only you can see this: not your team lead, a partner, your firm&apos;s admin or Midiora. It is deleted by itself after{" "}
        {data.retentionDays} days.{" "}
        {data.oldest ? `Kept now: ${data.activities} blocks, the oldest from ${formatDay(data.oldest)}.` : "Nothing is kept right now."}
      </p>
      <div className="mb-4 flex flex-wrap items-center gap-2">
        <Button variant="outline" size="icon" aria-label="Previous day" onClick={() => setDay(addDays(day, -1))}>
          <ChevronLeft />
        </Button>
        <Input
          type="date"
          aria-label="Day"
          className="w-44"
          min="2000-01-01"
          max={today}
          value={day}
          onChange={(e) => e.target.value && setDay(e.target.value)}
        />
        <Button variant="outline" size="icon" aria-label="Next day" disabled={day >= today} onClick={() => setDay(addDays(day, 1))}>
          <ChevronRight />
        </Button>
        <Button variant="outline" className="ml-auto" disabled={busy || blocks.length === 0} onClick={confirmDay}>
          <Trash2 /> Delete this day
        </Button>
      </div>
      <ErrorText>{error ? errorMessage(error) : null}</ErrorText>
      <Table>
        <TableHeader>
          <TableRow>
            <TableHead>Time</TableHead>
            <TableHead>What</TableHead>
            <TableHead>Device</TableHead>
            <TableHead />
          </TableRow>
        </TableHeader>
        <TableBody>
          {shown.visible.map((a) => (
            <TableRow key={a.id}>
              <TableCell className="whitespace-nowrap align-top tabular-nums">
                {clock(a.startedAt)}
                {a.endedAt && `–${clock(a.endedAt)}`}
              </TableCell>
              <TableCell>
                {a.title ?? a.app ?? "No title"}
                <p className="break-all text-xs text-muted-foreground">{[a.title && a.app, a.reference].filter(Boolean).join(" · ")}</p>
              </TableCell>
              <TableCell>{a.device ?? "—"}</TableCell>
              <TableCell className="text-right">
                <Button
                  size="sm"
                  variant="ghost"
                  disabled={busy}
                  aria-label={`Delete ${a.title ?? a.app ?? "block"} of ${clock(a.startedAt)}`}
                  onClick={() => confirmOne(a)}
                >
                  <Trash2 />
                </Button>
              </TableCell>
            </TableRow>
          ))}
          {list.data && blocks.length === 0 && (
            <TableRow>
              <TableCell colSpan={4} className="text-center text-muted-foreground">
                Nothing was captured on this day.
              </TableCell>
            </TableRow>
          )}
        </TableBody>
      </Table>
      <ShowMore list={shown} />
    </section>
  )
}

/** What bookings taught the inbox, and forgetting it. */
const Learned: React.FC<{ count: number }> = ({ count }) => {
  const queryClient = useQueryClient()
  const forget = useForgetWhatMyInboxLearned({ mutation: { onSettled: () => refreshMyData(queryClient) } })
  const confirm = () => {
    if (window.confirm("Clear everything your inbox learned? This cannot be undone. Time you already booked stays.")) forget.mutate()
  }

  return (
    <section className="mt-8">
      <h2 className="text-lg font-semibold">What your inbox learned</h2>
      <p className="mb-4 max-w-3xl text-sm text-muted-foreground">
        When you book time, your inbox remembers which client that title or address was for, so it can suggest the same client next time. It is
        kept in scrambled form, only for your own suggestions, and goes by itself after a year without use. After clearing, it learns again from what
        you book next.
      </p>
      <div className="flex flex-wrap items-center gap-3 text-sm">
        <span>{count === 0 ? "Nothing is remembered right now." : `Remembered now: ${count} ${count === 1 ? "title or address" : "titles and addresses"}.`}</span>
        <Button variant="outline" disabled={forget.isPending || count === 0} onClick={confirm}>
          <Trash2 /> Clear what it learned
        </Button>
      </div>
      <ErrorText>{forget.error ? errorMessage(forget.error) : null}</ErrorText>
    </section>
  )
}

/** Who can see confirmed time, and what they did with it. */
const WhoSawMyTime: React.FC<{ data: MyDataResponse }> = ({ data }) => {
  const { user } = useAuth()
  const [period] = useState(() => {
    const to = isoDate(new Date())
    return { from: addDays(to, -30), to }
  })
  const decisions = useListMyTimeDecisions(period)
  const rows = decisions.data?.data ?? []
  const shown = useShowMore(rows, "", 10)
  const names = (approves: boolean) => data.viewers.filter((v) => v.approves === approves).map((v) => v.name).join(", ")

  return (
    <section className="mt-8">
      <h2 className="text-lg font-semibold">Who sees my time</h2>
      <p className="mb-4 text-sm text-muted-foreground">
        Others see an entry only after you confirm it: the client, the minutes, the amount and your description, never what was captured.
      </p>
      <dl className="mb-4 space-y-1 text-sm">
        <div className="flex flex-wrap gap-x-2">
          <dt className="font-medium">Approves it:</dt>
          <dd>{names(true) || (can(user, "FirmTime")
              ? "nobody yet. A partner's time needs a second partner, or the firm setting for a firm with one partner."
              : "nobody yet. A firm admin sets who leads your team.")}</dd>
        </div>
        {names(false) && (
          <div className="flex flex-wrap gap-x-2">
            <dt className="font-medium">Can see it:</dt>
            <dd>{names(false)}</dd>
          </div>
        )}
      </dl>
      <ErrorText>{decisions.error ? errorMessage(decisions.error) : null}</ErrorText>
      <Table>
        <TableHeader>
          <TableRow>
            <TableHead>In the last 30 days</TableHead>
            <TableHead>Who</TableHead>
            <TableHead>What</TableHead>
            <TableHead className="text-right">Entries</TableHead>
          </TableRow>
        </TableHeader>
        <TableBody>
          {shown.visible.map((d) => (
            <TableRow key={`${d.day} ${d.by} ${d.what}`}>
              <TableCell className="whitespace-nowrap">{formatDay(d.day)}</TableCell>
              <TableCell>{d.by}</TableCell>
              <TableCell>
                <TimeStatusBadge status={d.what} />
              </TableCell>
              <TableCell className="text-right tabular-nums">{d.entries}</TableCell>
            </TableRow>
          ))}
          {decisions.data && rows.length === 0 && (
            <TableRow>
              <TableCell colSpan={4} className="text-center text-muted-foreground">
                Nobody approved, returned or exported your time.
              </TableCell>
            </TableRow>
          )}
        </TableBody>
      </Table>
      <ShowMore list={shown} />
      <p className="mt-2 text-sm text-muted-foreground">
        Midiora records decisions and exports, not who only looked. Per entry you find them in{" "}
        <Link className="underline" to="/time">
          My time
        </Link>
        .
      </p>
    </section>
  )
}

/** Whether the firm counts how suggestions ended, and what that says about this person: nothing. */
const PilotReportNote: React.FC = () => {
  const settings = useGetFirmSettings().data?.data
  if (!settings) return null
  return (
    <section className="mt-8">
      <h2 className="text-lg font-semibold">Pilot report</h2>
      <p className="max-w-3xl text-sm text-muted-foreground">
        {settings.pilotReportFrom
          ? `Your firm switched it on on ${formatDay(settings.pilotReportFrom)}. Each week Midiora counts for the whole firm together how many suggestions were booked unchanged, corrected, rejected or left open, for how many minutes, and from which source. Partners see those totals. They hold no names, clients, titles or days, and a week in which fewer than five people decided on suggestions is not counted. Nobody can see from it what you did.`
          : "Off. Your firm does not count how suggestions ended."}
      </p>
    </section>
  )
}

const MyDataView: React.FC = () => {
  const { user } = useAuth()
  const works = can(user, "OwnWork")
  const query = useMyData()
  const data = query.data?.data

  return (
    <div className="max-w-5xl">
      <PageHeader title="My data and privacy" description="What Midiora keeps about you, who sees it, and how to stop or delete it." />
      <ErrorText>{query.error ? errorMessage(query.error) : null}</ErrorText>
      {data && works && (
        <>
          <PauseCard pause={data.pause} />
          <Microsoft365Card />
          <Captured data={data} />
          <Learned count={data.learned} />
          <WhoSawMyTime data={data} />
          <PilotReportNote />
        </>
      )}
      {data && !works && (
        <p className="max-w-2xl text-sm">
          You manage the firm and keep no time in Midiora, so nothing of your work is captured. Your changes to people, teams and
          settings are in the audit log, with your name. How you sign in is on the{" "}
          <Link className="underline" to="/account/security">
            Security
          </Link>{" "}
          page. Employees&apos; captured activity is deleted after {data.retentionDays} days, and you cannot see it.
        </p>
      )}
    </div>
  )
}

export default MyDataView
