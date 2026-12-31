import type React from "react"
import { Fragment, useMemo, useState } from "react"
import { useInfiniteQuery, useQueryClient } from "@tanstack/react-query"
import { ChevronDown, ChevronRight } from "lucide-react"
import { DownloadIcon, ShieldAlertIcon, ShieldCheckIcon } from "@/components/icons"
import {
  getListAuditEventsQueryKey,
  listAuditEvents,
  useExportAuditEvents,
  useVerifyAuditLog,
} from "@/api/generated/endpoints/audit/audit"
import { useListServiceTypes } from "@/api/generated/endpoints/service-types/service-types"
import { useListTeams } from "@/api/generated/endpoints/teams/teams"
import { useListColleagues } from "@/api/generated/endpoints/users/users"
import type { AuditEventResponse } from "@/api/generated/model"
import { Button } from "@/components/ui/button"
import { Combobox } from "@/components/ui/combobox"
import { ErrorText, Field, PageHeader, Select } from "@/components/ui/field"
import { Input } from "@/components/ui/input"
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table"
import { useAuth } from "@/context/AuthContext"
import { actionName, actorName, auditTypes, describeAudit, type AuditLine } from "@/lib/auditText"
import { csvFromServer } from "@/lib/csvText"
import { saveCsv } from "@/lib/download"
import { errorMessage, formatTime, isoDate } from "@/lib/forms"
import { can } from "@/lib/roles"
import { tr } from "@/lib/i18n"

const pageSize = 100

/** Whether the log is as it was written. The server works out every link of the chain again. */
const Verification: React.FC = () => {
  const check = useVerifyAuditLog({ query: { staleTime: 5 * 60_000 } })
  if (check.error) return <ErrorText>{tr("The log could not be checked: {0}", errorMessage(check.error))}</ErrorText>
  const result = check.data?.data
  if (!result) return <p className="text-sm text-muted-foreground">{tr("Checking the log…")}</p>
  if (!result.valid)
    return (
      <div
        role="alert"
        className="flex gap-2 rounded-md border border-destructive/40 bg-destructive/5 px-3 py-2 text-sm text-destructive"
      >
        <ShieldAlertIcon className="size-5 shrink-0" />
        <p>
          {tr("The log was changed or is incomplete{0}. Leave everything as it is and contact Midiora.", result.firstBroken ? tr(", from event {0}", result.firstBroken) : "")}
        </p>
      </div>
    )
  return (
    <p className="flex items-center gap-2 text-sm text-green-800">
      <ShieldCheckIcon className="size-5 shrink-0" />
      <span>
        {tr("Complete and unchanged: {0} events.", result.events)}{" "}
        {result.anchoredAt
          ? tr("Last checked against the copy of {0}.", formatTime(result.anchoredAt))
          : tr("The first copy outside the database is still to be made; that happens every day.")}
      </span>
    </p>
  )
}

const Details: React.FC<{ event: AuditEventResponse; changes: AuditLine["changes"] }> = ({ event, changes }) => (
  <>
    {event.detailsHidden ? (
      <p>{tr("This is about someone's time. A firm admin sees that it changed, not what is in it.")}</p>
    ) : changes.length === 0 ? (
      <p>{tr("No values were recorded.")}</p>
    ) : (
      <dl className="space-y-1">
        {changes.map((c) => (
          <div key={c.field} className="flex flex-wrap gap-x-2">
            <dt className="font-medium">{c.field}:</dt>
            <dd className="break-all">
              {event.action === "Updated" ? `${c.before} → ${c.after}` : event.action === "Deleted" ? c.before : c.after}
            </dd>
          </div>
        ))}
      </dl>
    )}
    <p className="mt-2 text-xs text-muted-foreground">
      {tr("{0}Record {1}", event.ipAddress && tr("From address {0}. ", event.ipAddress), event.entityId)}
    </p>
  </>
)

const AuditView: React.FC = () => {
  const { user } = useAuth()
  const queryClient = useQueryClient()
  const [today] = useState(() => isoDate(new Date()))
  const [actor, setActor] = useState("")
  const [type, setType] = useState("")
  const [from, setFrom] = useState(() => isoDate(new Date(Date.now() - 30 * 86_400_000)))
  const [to, setTo] = useState(today)
  const [open, setOpen] = useState<number | null>(null)

  const colleagues = useListColleagues()
  const teams = useListTeams({ query: { enabled: can(user, "UsersManage") } })
  const services = useListServiceTypes({ includeInactive: true })
  const names = useMemo(
    () =>
      new Map<string, string>([
        ...(colleagues.data?.data ?? []).map((c): [string, string] => [c.id, c.displayName]),
        ...(teams.data?.data ?? []).map((t): [string, string] => [t.id, t.name]),
        ...(services.data?.data ?? []).flatMap((s): [string, string][] => [
          [s.id, s.name],
          ...s.prices.map((p, i): [string, string] => [p.id, i === 0 ? tr("{0}, first price", s.name) : tr("{0}, from {1}", s.name, p.validFrom)]),
        ]),
      ]),
    [colleagues.data, teams.data, services.data],
  )

  const complete = from !== "" && to !== "" && from <= to
  const params = { ActorId: actor || undefined, EntityType: type || undefined, From: from, To: to, take: pageSize }
  const log = useInfiniteQuery({
    queryKey: [...getListAuditEventsQueryKey(params), "pages"],
    queryFn: async ({ pageParam, signal }) => (await listAuditEvents({ ...params, before: pageParam }, { signal })).data,
    initialPageParam: undefined as number | undefined,
    getNextPageParam: (last) => (last.length === pageSize ? last[last.length - 1].id : undefined),
    enabled: complete,
  })
  const events = complete ? (log.data?.pages.flat() ?? []) : []

  const download = useExportAuditEvents({
    mutation: {
      onSuccess: (response, { data }) => {
        const file = csvFromServer(String(response.data), {
          who: actorName,
          action: actionName,
          record: (value) => auditTypes[value] ?? value,
          before: (value) => (value === "(hidden: someone's time)" ? tr("(hidden: someone's time)") : value),
        })
        saveCsv(file, `midiora-audit-log-${data.from}-${data.to}.csv`)
        return queryClient.invalidateQueries({ queryKey: getListAuditEventsQueryKey() }) // the export is in the log now
      },
    },
  })
  const error = download.error ?? log.error ?? colleagues.error

  return (
    <div>
      <PageHeader
        title={tr("Audit log")}
        description={tr("Every change in your firm: who did what, and when. Exporting it is recorded too.")}
      >
        <Button
          variant="outline"
          disabled={!complete || download.isPending}
          onClick={() => download.mutate({ data: { actorId: actor || null, entityType: type || null, from, to } })}
        >
          <DownloadIcon /> {tr("Export")}
        </Button>
      </PageHeader>

      <Verification />

      <div className="my-4 grid gap-3 sm:grid-cols-2 xl:grid-cols-4">
        <Field label={tr("Who did it")}>
          <Combobox
            value={actor}
            onChange={setActor}
            emptyLabel={tr("Everyone")}
            options={(colleagues.data?.data ?? []).map((c) => ({ value: c.id, label: c.displayName }))}
          />
        </Field>
        <Field label={tr("About")}>
          <Select value={type} onChange={(e) => setType(e.target.value)}>
            <option value="">{tr("Everything")}</option>
            {Object.entries(auditTypes).map(([value, label]) => (
              <option key={value} value={value}>
                {label}
              </option>
            ))}
          </Select>
        </Field>
        <Field label={tr("From")}>
          <Input type="date" min="2000-01-01" max={to || today} value={from} onChange={(e) => setFrom(e.target.value)} />
        </Field>
        <Field label={tr("To")}>
          <Input type="date" min={from || "2000-01-01"} max={today} value={to} onChange={(e) => setTo(e.target.value)} />
        </Field>
      </div>

      <ErrorText>
        {!complete ? tr("Choose a first and a last day, in that order.") : error ? errorMessage(error) : null}
      </ErrorText>
      <Table>
        <TableHeader>
          <TableRow>
            <TableHead>{tr("When")}</TableHead>
            <TableHead>{tr("Who")}</TableHead>
            <TableHead>{tr("What")}</TableHead>
            <TableHead>{tr("About")}</TableHead>
            <TableHead />
          </TableRow>
        </TableHeader>
        <TableBody>
          {events.map((e) => {
            const { what, record, changes } = describeAudit(e, names)
            const shown = open === e.id
            return (
              <Fragment key={e.id}>
                <TableRow>
                  <TableCell className="whitespace-nowrap">{formatTime(e.at)}</TableCell>
                  <TableCell>{actorName(e.actorEmail)}</TableCell>
                  <TableCell>{what}</TableCell>
                  <TableCell>{record}</TableCell>
                  <TableCell className="text-right">
                    <Button
                      variant="ghost"
                      size="sm"
                      aria-expanded={shown}
                      onClick={() => setOpen(shown ? null : e.id)}
                    >
                      {shown ? <ChevronDown /> : <ChevronRight />} {tr("Details")}
                    </Button>
                  </TableCell>
                </TableRow>
                {shown && (
                  <TableRow className="bg-muted/40 hover:bg-muted/40">
                    <TableCell colSpan={5}>
                      <Details event={e} changes={changes} />
                    </TableCell>
                  </TableRow>
                )}
              </Fragment>
            )
          })}
          {complete && log.data && events.length === 0 && (
            <TableRow>
              <TableCell colSpan={5} className="text-center text-muted-foreground">
                {tr("Nothing in this period.")}
              </TableCell>
            </TableRow>
          )}
        </TableBody>
      </Table>
      {log.hasNextPage && (
        <div className="mt-4 text-center">
          <Button variant="outline" disabled={log.isFetchingNextPage} onClick={() => log.fetchNextPage()}>
            {tr("Show older")}
          </Button>
        </div>
      )}
    </div>
  )
}

export default AuditView
