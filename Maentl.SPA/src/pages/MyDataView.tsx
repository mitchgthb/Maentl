import type React from "react"
import { useState } from "react"
import { Link } from "react-router"
import { useQueryClient } from "@tanstack/react-query"
import { ChevronLeft, ChevronRight } from "lucide-react"
import { BinIcon, PauseIcon, PlayIcon } from "@/components/icons"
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
import { recordedTitle, tr } from "@/lib/i18n"
import { trNodes } from "@/lib/trNodes"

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
        <CardTitle>{pause.paused ? tr("Recording is paused") : tr("Pause recording")}</CardTitle>
        <CardDescription>
          {pause.paused
            ? tr("On all your devices, {0}. Nothing from this time is kept.", pause.until ? tr("until {0}", formatTime(pause.until)) : tr("until you resume"))
            : tr("Stops all your devices within a minute. Nothing from a pause is kept, and nobody can see that you paused.")}
        </CardDescription>
      </CardHeader>
      <CardContent className="flex flex-wrap gap-2">
        {pause.paused ? (
          <Button disabled={busy} onClick={() => resume.mutate()}>
            <PlayIcon /> {tr("Resume")}
          </Button>
        ) : (
          <>
            {[15, 60].map((minutes) => (
              <Button key={minutes} variant="outline" disabled={busy} onClick={() => start.mutate({ data: { minutes } })}>
                <PauseIcon /> {minutes === 60 ? tr("1 hour") : tr("{0} minutes", minutes)}
              </Button>
            ))}
            <Button variant="outline" disabled={busy} onClick={() => start.mutate({ data: {} })}>
              <PauseIcon /> {tr("Until I resume")}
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
    if (window.confirm(tr("Delete \"{0}\" of {1}? This cannot be undone.", recordedTitle(a.title) ?? a.app ?? tr("this block"), clock(a.startedAt)))) remove.mutate({ id: a.id })
  }
  const confirmDay = () => {
    if (window.confirm(tr("Delete everything captured on {0} ({1} blocks)? This cannot be undone. Time you already booked stays.", formatDay(day), blocks.length)))
      removeAll.mutate({ params: period })
  }

  return (
    <section className="mt-8">
      <h2 className="text-lg font-semibold">{tr("What was captured")}</h2>
      <p className="mb-4 text-sm text-muted-foreground">
        {tr("Only you can see this: not your team lead, a partner, your firm's admin or Midiora. It is deleted by itself after {0} days.", data.retentionDays)}{" "}
        {data.oldest ? tr("Kept now: {0} blocks, the oldest from {1}.", data.activities, formatDay(data.oldest)) : tr("Nothing is kept right now.")}
      </p>
      <div className="mb-4 flex flex-wrap items-center gap-2">
        <Button variant="outline" size="icon" aria-label={tr("Previous day")} onClick={() => setDay(addDays(day, -1))}>
          <ChevronLeft />
        </Button>
        <Input
          type="date"
          aria-label={tr("Day")}
          className="w-44"
          min="2000-01-01"
          max={today}
          value={day}
          onChange={(e) => e.target.value && setDay(e.target.value)}
        />
        <Button variant="outline" size="icon" aria-label={tr("Next day")} disabled={day >= today} onClick={() => setDay(addDays(day, 1))}>
          <ChevronRight />
        </Button>
        <Button variant="outline" className="ml-auto" disabled={busy || blocks.length === 0} onClick={confirmDay}>
          <BinIcon /> {tr("Delete this day")}
        </Button>
      </div>
      <ErrorText>{error ? errorMessage(error) : null}</ErrorText>
      <Table>
        <TableHeader>
          <TableRow>
            <TableHead>{tr("Time")}</TableHead>
            <TableHead>{tr("What")}</TableHead>
            <TableHead>{tr("Device")}</TableHead>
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
                {recordedTitle(a.title) ?? a.app ?? tr("No title")}
                <p className="break-all text-xs text-muted-foreground">{[a.title && a.app, a.reference].filter(Boolean).join(" · ")}</p>
              </TableCell>
              <TableCell>{a.device ?? "—"}</TableCell>
              <TableCell className="text-right">
                <Button
                  size="sm"
                  variant="ghost"
                  disabled={busy}
                  aria-label={tr("Delete {0} of {1}", recordedTitle(a.title) ?? a.app ?? tr("this block"), clock(a.startedAt))}
                  onClick={() => confirmOne(a)}
                >
                  <BinIcon />
                </Button>
              </TableCell>
            </TableRow>
          ))}
          {list.data && blocks.length === 0 && (
            <TableRow>
              <TableCell colSpan={4} className="text-center text-muted-foreground">
                {tr("Nothing was captured on this day.")}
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
    if (window.confirm(tr("Clear everything your inbox learned? This cannot be undone. Time you already booked stays."))) forget.mutate()
  }

  return (
    <section className="mt-8">
      <h2 className="text-lg font-semibold">{tr("What your inbox learned")}</h2>
      <p className="mb-4 max-w-3xl text-sm text-muted-foreground">
        {tr("When you book time, your inbox remembers which client that title or address was for, so it can suggest the same client next time. It is kept in scrambled form, only for your own suggestions, and goes by itself after a year without use. After clearing, it learns again from what you book next.")}
      </p>
      <div className="flex flex-wrap items-center gap-3 text-sm">
        <span>{count === 0 ? tr("Nothing is remembered right now.") : tr("Remembered now: {0} {1}.", count, count === 1 ? tr("title or address") : tr("titles and addresses"))}</span>
        <Button variant="outline" disabled={forget.isPending || count === 0} onClick={confirm}>
          <BinIcon /> {tr("Clear what it learned")}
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
      <h2 className="text-lg font-semibold">{tr("Who sees my time")}</h2>
      <p className="mb-4 text-sm text-muted-foreground">
        {tr("Others see an entry only after you confirm it: the client, the minutes, the amount and your description, never what was captured.")}
      </p>
      <dl className="mb-4 space-y-1 text-sm">
        <div className="flex flex-wrap gap-x-2">
          <dt className="font-medium">{tr("Approves it:")}</dt>
          <dd>{names(true) || (can(user, "FirmTime")
              ? tr("nobody yet. A partner's time needs a second partner, or the firm setting for a firm with one partner.")
              : tr("nobody yet. A firm admin sets who leads your team."))}</dd>
        </div>
        {names(false) && (
          <div className="flex flex-wrap gap-x-2">
            <dt className="font-medium">{tr("Can see it:")}</dt>
            <dd>{names(false)}</dd>
          </div>
        )}
      </dl>
      <ErrorText>{decisions.error ? errorMessage(decisions.error) : null}</ErrorText>
      <Table>
        <TableHeader>
          <TableRow>
            <TableHead>{tr("In the last 30 days")}</TableHead>
            <TableHead>{tr("Who")}</TableHead>
            <TableHead>{tr("What")}</TableHead>
            <TableHead className="text-right">{tr("Entries")}</TableHead>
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
                {tr("Nobody approved, returned or exported your time.")}
              </TableCell>
            </TableRow>
          )}
        </TableBody>
      </Table>
      <ShowMore list={shown} />
      <p className="mt-2 text-sm text-muted-foreground">
        {tr("Midiora records decisions and exports, not who only looked. Per entry you find them in")}{" "}
        <Link className="underline" to="/time">
          {tr("My time")}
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
      <h2 className="text-lg font-semibold">{tr("Pilot report")}</h2>
      <p className="max-w-3xl text-sm text-muted-foreground">
        {settings.pilotReportFrom
          ? tr("Your firm switched it on on {0}. Each week Midiora counts for the whole firm together how many suggestions were booked unchanged, corrected, rejected or left open, for how many minutes, and from which source. Partners see those totals. They hold no names, clients, titles or days, and a week in which fewer than five people decided on suggestions is not counted. Nobody can see from it what you did.", formatDay(settings.pilotReportFrom))
          : tr("Off. Your firm does not count how suggestions ended.")}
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
      <PageHeader title={tr("My data and privacy")} description={tr("What Midiora keeps about you, who sees it, and how to stop or delete it.")} />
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
          {trNodes("You manage the firm and keep no time in Midiora, so nothing of your work is captured. Your changes to people, teams and settings are in the audit log, with your name. How you sign in is on the {0} page. Employees' captured activity is deleted after {1} days, and you cannot see it.", <Link className="underline" to="/account/security">
            {tr("Security")}
          </Link>, data.retentionDays)}
        </p>
      )}
    </div>
  )
}

export default MyDataView
