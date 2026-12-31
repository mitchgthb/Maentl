import { useState } from "react"
import { Controller, useForm, useWatch } from "react-hook-form"
import { useQueryClient } from "@tanstack/react-query"
import { Check, Plus } from "lucide-react"
import { BinIcon, PencilIcon } from "@/components/icons"
import {
  useConfirmTimeEntry,
  useCreateTimeEntry,
  useDeleteTimeEntry,
  useGetTimeTodo,
  useListMyTimeEntries,
  useListReturnedTimeEntries,
  useUpdateTimeEntry,
} from "@/api/generated/endpoints/time-entries/time-entries"
import { CreateTimeEntryBody } from "@/api/generated/zod/time-entries/time-entries.zod"
import { ChargeBasis, TimeEntryStatus, type TimeEntryRequest, type TimeEntryResponse } from "@/api/generated/model"
import PeriodButtons from "@/components/PeriodButtons"
import WeekStrip from "@/components/WeekStrip"
import { Button } from "@/components/ui/button"
import { ShowMore } from "@/components/ui/show-more"
import { useShowMore } from "@/lib/showMore"
import { Combobox } from "@/components/ui/combobox"
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card"
import { Badge, ErrorText, Field, PageHeader, Select } from "@/components/ui/field"
import { Input } from "@/components/ui/input"
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table"
import { TimeHistory, TimeStatusBadge } from "@/pages/timeStatus"
import { refreshTime } from "@/lib/timeQueries"
import { useWorkChoices } from "@/lib/workChoices"
import { addDays, blankToNull, errorMessage, formatMinutes, formatMoney, isoDate, monthStart, payloadResolver } from "@/lib/forms"
import { chargeBases } from "@/lib/chargeBasis"
import { constrain, rules } from "@/lib/inputRules"
import { locale, tr } from "@/lib/i18n"

interface TimeForm {
  /** "d:<dossier id>" for client work, "i:<category id>" for internal time, "" for neither. */
  workFor: string
  workDate: string
  hours: string
  minutes: string
  chargeBasis: ChargeBasis
  isBillable: boolean
  description: string
}

/** The form's values for a draft being edited, or for new time. */
const formValues = (entry?: TimeEntryResponse): TimeForm =>
  entry
    ? {
        workFor: entry.dossierId ? `d:${entry.dossierId}` : entry.isInternal && entry.serviceTypeId ? `i:${entry.serviceTypeId}` : "",
        workDate: entry.workDate,
        hours: String(Math.floor(entry.actualMinutes / 60)),
        minutes: String(entry.actualMinutes % 60),
        chargeBasis: entry.chargeBasis,
        isBillable: entry.isBillable,
        description: entry.description ?? "",
      }
    : {
        workFor: "",
        workDate: isoDate(new Date()),
        hours: "0",
        minutes: "30",
        chargeBasis: ChargeBasis.Standard,
        isBillable: true,
        description: "",
      }

/** Logs new time, or changes a draft when one is given. */
const TimeEditor: React.FC<{ entry?: TimeEntryResponse; onDone: () => void }> = ({ entry, onDone }) => {
  const queryClient = useQueryClient()
  const work = useWorkChoices()
  const create = useCreateTimeEntry()
  const update = useUpdateTimeEntry()
  const saveError = entry ? update.error : create.error

  const form = useForm<TimeForm, unknown, TimeEntryRequest>({
    defaultValues: formValues(entry),
    resolver: payloadResolver(CreateTimeEntryBody, (v: TimeForm) => {
      const internal = v.workFor.startsWith("i:")
      const dossierId = v.workFor.startsWith("d:") ? v.workFor.slice(2) : null
      return {
        dossierId,
        serviceTypeId: internal ? v.workFor.slice(2) : dossierId ? (work.dossier(dossierId)?.serviceTypeId ?? entry?.serviceTypeId ?? null) : null,
        workDate: v.workDate,
        actualMinutes: Number(v.hours || 0) * 60 + Number(v.minutes || 0),
        chargeBasis: v.chargeBasis,
        isBillable: internal ? false : v.isBillable, // internal time is never billed
        description: blankToNull(v.description),
      }
    }, { actualMinutes: "minutes", dossierId: "workFor", serviceTypeId: "workFor" }),
  })
  const { errors } = form.formState
  const isInternal = useWatch({ control: form.control, name: "workFor" }).startsWith("i:")

  // The dossier sets the charge basis; it can still be changed per entry.
  const pickWork = (value: string) => {
    const dossier = value.startsWith("d:") ? work.dossier(value.slice(2)) : undefined
    if (dossier) form.setValue("chargeBasis", dossier.chargeBasis)
    if (value.startsWith("i:")) form.setValue("isBillable", false)
  }

  const submit = form.handleSubmit(async (body) => {
    if (entry) await update.mutateAsync({ id: entry.id, data: body })
    else await create.mutateAsync({ data: body })
    await refreshTime(queryClient)
    onDone()
  })

  return (
    <Card className="mb-6">
      <CardHeader>
        <CardTitle>{!entry ? tr("Log time") : entry.status === TimeEntryStatus.Returned ? tr("Correct returned entry") : tr("Edit draft")}</CardTitle>
      </CardHeader>
      <CardContent>
        {entry?.status === TimeEntryStatus.Returned && (
          <p className="mb-4 whitespace-pre-line rounded-md bg-amber-50 px-3 py-2 text-sm text-amber-900">
            {tr("{0} asks: {1}", entry.returnedBy ?? tr("Your approver"), entry.returnNote)}
          </p>
        )}
        <form onSubmit={submit} className="grid gap-4 md:grid-cols-4" noValidate>
          <Field label={tr("Work for")} error={errors.workFor?.message} className="md:col-span-2">
            <Controller
              control={form.control}
              name="workFor"
              render={({ field }) => (
                <Combobox
                  aria-label={tr("Work for")}
                  value={field.value}
                  onChange={(value) => {
                    field.onChange(value)
                    pickWork(value)
                  }}
                  options={work.options}
                  onSearch={work.onSearch}
                  loading={work.loading}
                  valueLabel={entry?.dossierTitle ?? entry?.serviceTypeName}
                  placeholder={tr("Type a client, number, service or year…")}
                  emptyLabel={tr("Choose a dossier or internal category…")}
                />
              )}
            />
          </Field>
          <Field label={tr("Date")} error={errors.workDate?.message}>
            <Input type="date" min="2000-01-01" max={isoDate(new Date())} {...form.register("workDate")} />
          </Field>
          <Field label={tr("Time")} error={errors.minutes?.message}>
            <div className="flex items-center gap-1">
              <Input aria-label={tr("Hours")} {...constrain(form.register("hours"), rules.digits(2))} autoComplete="off" />
              <span>u</span>
              <Input aria-label={tr("Minutes")} {...constrain(form.register("minutes"), rules.digits(2))} autoComplete="off" />
              <span>m</span>
            </div>
          </Field>
          <Field label={tr("Charge basis")} error={errors.chargeBasis?.message}>
            <Select {...form.register("chargeBasis")} disabled={isInternal}>
              {chargeBases.map((b) => (
                <option key={b.basis} value={b.basis}>
                  {b.label}
                </option>
              ))}
            </Select>
          </Field>
          <Field label={tr("Description")} error={errors.description?.message} className="md:col-span-2">
            <Input {...constrain(form.register("description"), rules.line(1000))} autoComplete="off" />
          </Field>
          <label className="flex items-center gap-2 self-end pb-2 text-sm">
            <input type="checkbox" {...form.register("isBillable")} disabled={isInternal} /> {tr("Billable")}
          </label>
          <p className="text-xs text-muted-foreground md:col-span-4">
            {tr("The amount is worked out by the server from the service's price on this date. Saved as a draft: you can change or delete it until you confirm it. Then the amount is final too.")}
          </p>
          <div className="flex items-center justify-end gap-2 md:col-span-4">
            <ErrorText>{saveError ? errorMessage(saveError) : null}</ErrorText>
            <Button type="button" variant="outline" onClick={onDone}>
              {tr("Cancel")}
            </Button>
            <Button type="submit" disabled={form.formState.isSubmitting || !work.ready}>
              {entry ? tr("Save changes") : tr("Save draft")}
            </Button>
          </div>
        </form>
      </CardContent>
    </Card>
  )
}

const mayChange = (e: TimeEntryResponse) => e.status === TimeEntryStatus.Draft || e.status === TimeEntryStatus.Returned

const dayName = (day: string) =>
  new Intl.DateTimeFormat(locale, { weekday: "short", day: "numeric", month: "short" }).format(new Date(`${day}T12:00:00`))

const TimeView: React.FC = () => {
  const queryClient = useQueryClient()
  const [creating, setCreating] = useState(false)
  const [editing, setEditing] = useState<TimeEntryResponse | null>(null)
  const [from, setFrom] = useState(() => monthStart())
  const [to, setTo] = useState(() => isoDate(new Date()))

  const entries = useListMyTimeEntries({ from, to })
  const returned = useListReturnedTimeEntries()
  const openDays = useGetTimeTodo().data?.data.openDays ?? []
  const refresh = { mutation: { onSuccess: () => refreshTime(queryClient) } }
  const confirm = useConfirmTimeEntry(refresh)
  const remove = useDeleteTimeEntry(refresh)
  // Returned entries come first, also those from before the chosen period.
  const sentBack = returned.data?.data ?? []
  const own = entries.data?.data ?? []
  // The rest newest first.
  const rows = [...sentBack, ...own.filter((e) => !sentBack.some((r) => r.id === e.id)).reverse()]
  const shown = useShowMore(rows, `${from} ${to}`)

  const total = own.reduce((sum, e) => sum + e.actualMinutes, 0)
  const charged = own.reduce((sum, e) => sum + (e.isBillable ? (e.chargedAmount ?? 0) : 0), 0)
  const busy = confirm.isPending || remove.isPending
  const today = isoDate(new Date())
  const show = (period: { from: string; to: string }) => {
    setFrom(period.from)
    setTo(period.to)
  }

  return (
    <div>
      <PageHeader title={tr("My time")} description={tr("Drafts stay editable; confirmed time goes to your approver, who approves it or returns it with a note.")}>
        <Button onClick={() => { setEditing(null); setCreating(true) }}>
          <Plus /> {tr("Log time")}
        </Button>
      </PageHeader>

      {creating && <TimeEditor onDone={() => setCreating(false)} />}
      {editing && <TimeEditor key={editing.id} entry={editing} onDone={() => setEditing(null)} />}

      <WeekStrip day={to} from={from} to={to} onDay={(day) => show({ from: day, to: day })} onWeek={(monday) => show({ from: monday, to: addDays(monday, 6) < today ? addDays(monday, 6) : today })} />

      <div className="mb-4 flex flex-wrap items-end gap-4">
        <PeriodButtons from={from} to={to} onPick={show} />
        <Field label={tr("From")}>
          <Input type="date" min="2000-01-01" max={to} value={from} onChange={(e) => setFrom(e.target.value)} />
        </Field>
        <Field label={tr("To")}>
          <Input type="date" min={from} max="2100-12-31" value={to} onChange={(e) => setTo(e.target.value)} />
        </Field>
        <p className="pb-2 text-sm text-muted-foreground">
          {tr("{0} logged · {1} billable", formatMinutes(total), formatMoney(charged))}
        </p>
      </div>

      {sentBack.length > 0 && (
        <p role="status" className="mb-4 rounded-md border border-amber-300 bg-amber-50 px-3 py-2 text-sm text-amber-900">
          {sentBack.length === 1
            ? tr("1 entry was returned to you. Correct it, or confirm it again as it is.")
            : tr("{0} entries were returned to you. Correct them, or confirm them again as they are.", sentBack.length)}
        </p>
      )}
      {openDays.length > 0 && (
        <p className="mb-4 rounded-md border bg-card px-3 py-2 text-sm">
          {tr("No confirmed time yet on {0}. Were you off? Then you can leave it.", openDays.map(dayName).join(", "))}
        </p>
      )}

      <ErrorText>
        {entries.error
          ? errorMessage(entries.error)
          : confirm.error
            ? errorMessage(confirm.error)
            : remove.error
              ? errorMessage(remove.error)
              : null}
      </ErrorText>
      <Table>
        <TableHeader>
          <TableRow>
            <TableHead>{tr("Date")}</TableHead>
            <TableHead>{tr("Dossier")}</TableHead>
            <TableHead>{tr("Description")}</TableHead>
            <TableHead>{tr("Time")}</TableHead>
            <TableHead>{tr("Amount")}</TableHead>
            <TableHead>{tr("Status")}</TableHead>
            <TableHead />
          </TableRow>
        </TableHeader>
        <TableBody>
          {shown.visible.map((e) => (
            <TableRow key={e.id}>
              <TableCell className="whitespace-nowrap">{e.workDate}</TableCell>
              <TableCell>
                {e.dossierTitle ?? (
                  <span className="flex items-center gap-2">
                    {e.serviceTypeName ?? tr("Internal")} {e.isInternal && <Badge>{tr("internal")}</Badge>}
                  </span>
                )}
              </TableCell>
              <TableCell>{e.description ?? ""}</TableCell>
              <TableCell className="whitespace-nowrap">{formatMinutes(e.actualMinutes)}</TableCell>
              <TableCell>
                {e.isBillable ? formatMoney(e.chargedAmount) : tr("not billable")}
                {e.isBillable && e.feeAlreadyCharged && <span className="block text-xs text-muted-foreground">{tr("fee already charged on this dossier")}</span>}
              </TableCell>
              <TableCell>
                <TimeStatusBadge status={e.status} />
                <TimeHistory entry={e} />
              </TableCell>
              <TableCell className="text-right">
                {mayChange(e) && (
                  <div className="flex justify-end gap-1">
                    <Button
                      size="sm"
                      variant="ghost"
                      disabled={busy}
                      aria-label={tr("Edit")}
                      onClick={() => {
                        setCreating(false)
                        setEditing(e)
                        window.scrollTo({ top: 0, behavior: "smooth" })
                      }}
                    >
                      <PencilIcon />
                    </Button>
                    <Button size="sm" variant="outline" disabled={busy} onClick={() => confirm.mutate({ id: e.id })}>
                      <Check /> {tr("Confirm")}
                    </Button>
                    <Button
                      size="sm"
                      variant="ghost"
                      disabled={busy}
                      aria-label={tr("Delete")}
                      onClick={() => {
                        if (editing?.id === e.id) setEditing(null)
                        remove.mutate({ id: e.id })
                      }}
                    >
                      <BinIcon />
                    </Button>
                  </div>
                )}
              </TableCell>
            </TableRow>
          ))}
          {!entries.isPending && rows.length === 0 && (
            <TableRow>
              <TableCell colSpan={7} className="text-center text-muted-foreground">
                {tr("No time in this period.")}
              </TableCell>
            </TableRow>
          )}
        </TableBody>
      </Table>
      <ShowMore list={shown} />
    </div>
  )
}

export default TimeView
