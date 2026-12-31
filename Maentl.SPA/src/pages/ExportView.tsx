import type React from "react"
import { useState } from "react"
import { useQueryClient } from "@tanstack/react-query"
import { DownloadIcon } from "@/components/icons"
import { useExportTimeEntries, useListTimeExports } from "@/api/generated/endpoints/time-entries/time-entries"
import PeriodButtons from "@/components/PeriodButtons"
import { Button } from "@/components/ui/button"
import { ShowMore } from "@/components/ui/show-more"
import { useShowMore } from "@/lib/showMore"
import { ErrorText, Field, PageHeader } from "@/components/ui/field"
import { Input } from "@/components/ui/input"
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table"
import type { ChargeBasis } from "@/api/generated/model"
import { chargeBasisLabel } from "@/lib/chargeBasis"
import { csvFromServer } from "@/lib/csvText"
import { saveCsv } from "@/lib/download"
import { addDays, errorMessage, formatDay, formatMinutes, formatTime, isoDate, monthStart } from "@/lib/forms"
import { refreshTime } from "@/lib/timeQueries"
import { tr } from "@/lib/i18n"

/** Approved time as a file, for invoicing or the firm's own administration. For partners. */
const ExportView: React.FC = () => {
  const queryClient = useQueryClient()
  const [today] = useState(() => isoDate(new Date()))
  const [from, setFrom] = useState(() => monthStart(-1))
  const [to, setTo] = useState(() => addDays(monthStart(), -1))
  const [includeExported, setIncludeExported] = useState(false)
  const complete = from !== "" && to !== "" && from <= to

  const exports = useListTimeExports()
  const download = useExportTimeEntries({
    mutation: {
      onSuccess: (response, { data }) => {
        const file = csvFromServer(String(response.data), {
          billable: (value) => tr(value),
          "charge basis": (value) => chargeBasisLabel(value as ChargeBasis),
        })
        saveCsv(file, `${tr("midiora-time")}-${data.from}-${data.to}.csv`)
        return refreshTime(queryClient)
      },
    },
  })
  const rows = exports.data?.data ?? []
  const shown = useShowMore(rows, "", 10)

  return (
    <div>
      <PageHeader title={tr("Export")} description={tr("Approved time as a CSV file that opens in Excel.")} />

      <form
        className="mb-2 flex flex-wrap items-end gap-4"
        onSubmit={(e) => {
          e.preventDefault()
          download.mutate({ data: { from, to, includeExported } })
        }}
      >
        <PeriodButtons
          from={from}
          to={to}
          onPick={(period) => {
            setFrom(period.from)
            setTo(period.to)
          }}
        />
        <Field label={tr("From")}>
          <Input type="date" min="2000-01-01" max={to || today} value={from} onChange={(e) => setFrom(e.target.value)} />
        </Field>
        <Field label={tr("To")}>
          <Input type="date" min={from || "2000-01-01"} max={today} value={to} onChange={(e) => setTo(e.target.value)} />
        </Field>
        <label className="flex items-center gap-2 pb-2 text-sm">
          <input type="checkbox" checked={includeExported} onChange={(e) => setIncludeExported(e.target.checked)} />
          {tr("Also what was exported before")}
        </label>
        <Button type="submit" disabled={!complete || download.isPending}>
          <DownloadIcon /> {tr("Export")}
        </Button>
      </form>
      <p className="mb-4 max-w-3xl text-sm text-muted-foreground">
        {tr("The file holds names of clients and colleagues: keep it only as long as you need it. Midiora keeps no copy. Exported time is marked, so the next file does not hold it twice. Colleagues see that you exported their time.")}
      </p>
      <ErrorText>
        {!complete
          ? tr("Choose a first and a last day, in that order.")
          : download.error
            ? errorMessage(download.error)
            : exports.error
              ? errorMessage(exports.error)
              : null}
      </ErrorText>

      <h2 className="mb-2 mt-8 text-lg font-semibold">{tr("Earlier exports")}</h2>
      <Table>
        <TableHeader>
          <TableRow>
            <TableHead>{tr("When")}</TableHead>
            <TableHead>{tr("Who")}</TableHead>
            <TableHead>{tr("Period")}</TableHead>
            <TableHead className="text-right">{tr("Entries")}</TableHead>
            <TableHead className="text-right">{tr("Time")}</TableHead>
          </TableRow>
        </TableHeader>
        <TableBody>
          {shown.visible.map((e) => (
            <TableRow key={e.id}>
              <TableCell className="whitespace-nowrap">{formatTime(e.at)}</TableCell>
              <TableCell>{e.by}</TableCell>
              <TableCell>
                {formatDay(e.from)} – {formatDay(e.to)}
                {e.includeExported && <span className="ml-2 text-xs text-muted-foreground">{tr("with earlier exports")}</span>}
              </TableCell>
              <TableCell className="text-right tabular-nums">{e.entries}</TableCell>
              <TableCell className="text-right tabular-nums">{formatMinutes(e.minutes)}</TableCell>
            </TableRow>
          ))}
          {exports.data && rows.length === 0 && (
            <TableRow>
              <TableCell colSpan={5} className="text-center text-muted-foreground">
                {tr("Nothing was exported yet.")}
              </TableCell>
            </TableRow>
          )}
        </TableBody>
      </Table>
      <ShowMore list={shown} />
    </div>
  )
}

export default ExportView
