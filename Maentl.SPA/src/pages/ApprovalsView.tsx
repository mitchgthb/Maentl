import { useState } from "react"
import { useQueryClient } from "@tanstack/react-query"
import { CheckCheck } from "lucide-react"
import {
  getListFirmTimeEntriesQueryKey,
  useApproveTimeEntry,
  useListFirmTimeEntries,
} from "@/api/generated/endpoints/time-entries/time-entries"
import { useListColleagues } from "@/api/generated/endpoints/users/users"
import { TimeEntryStatus } from "@/api/generated/model"
import { Button } from "@/components/ui/button"
import { Combobox } from "@/components/ui/combobox"
import { ErrorText, Field, PageHeader } from "@/components/ui/field"
import { Input } from "@/components/ui/input"
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table"
import { useAuth } from "@/context/AuthContext"
import { errorMessage, formatMinutes, formatMoney, isoDate } from "@/lib/forms"
import { TimeStatusBadge } from "@/pages/timeStatus"

/** Managers and partners approve confirmed time of their colleagues (never their own; the server checks). */
const ApprovalsView: React.FC = () => {
  const { user } = useAuth()
  const queryClient = useQueryClient()
  const [from, setFrom] = useState(() => {
    const d = new Date()
    return isoDate(new Date(d.getFullYear(), d.getMonth() - 1, 1))
  })
  const [to, setTo] = useState(() => isoDate(new Date()))
  const [userId, setUserId] = useState("")
  const [onlyOpen, setOnlyOpen] = useState(true)

  const users = useListColleagues()
  const entries = useListFirmTimeEntries({ from, to, userId: userId || undefined })
  const approve = useApproveTimeEntry({
    mutation: { onSuccess: () => queryClient.invalidateQueries({ queryKey: getListFirmTimeEntriesQueryKey() }) },
  })

  const names = new Map(users.data?.data.map((u) => [u.id, u.displayName]))
  const rows = (entries.data?.data ?? []).filter((e) => !onlyOpen || e.status === TimeEntryStatus.Confirmed)

  return (
    <div>
      <PageHeader title="Approvals" description="Confirmed time from your colleagues, ready for approval." />

      <div className="mb-4 flex flex-wrap items-end gap-4">
        <Field label="From">
          <Input type="date" min="2000-01-01" max={to} value={from} onChange={(e) => setFrom(e.target.value)} />
        </Field>
        <Field label="To">
          <Input type="date" min={from} max="2100-12-31" value={to} onChange={(e) => setTo(e.target.value)} />
        </Field>
        <Field label="Colleague">
          <Combobox
            aria-label="Colleague"
            className="w-64"
            value={userId}
            onChange={setUserId}
            options={(users.data?.data ?? []).map((u) => ({ value: u.id, label: u.displayName }))}
            placeholder="Type a name…"
            emptyLabel="Everyone"
          />
        </Field>
        <label className="flex items-center gap-2 pb-2 text-sm">
          <input type="checkbox" checked={onlyOpen} onChange={(e) => setOnlyOpen(e.target.checked)} />
          Only waiting for approval
        </label>
      </div>

      <ErrorText>
        {entries.error ? errorMessage(entries.error) : approve.error ? errorMessage(approve.error) : null}
      </ErrorText>
      <Table>
        <TableHeader>
          <TableRow>
            <TableHead>Colleague</TableHead>
            <TableHead>Date</TableHead>
            <TableHead>Dossier</TableHead>
            <TableHead>Time</TableHead>
            <TableHead>Amount</TableHead>
            <TableHead>Status</TableHead>
            <TableHead />
          </TableRow>
        </TableHeader>
        <TableBody>
          {rows.map((e) => (
            <TableRow key={e.id}>
              <TableCell>{names.get(e.userId) ?? "—"}</TableCell>
              <TableCell>{e.workDate}</TableCell>
              <TableCell>{e.dossierTitle ?? `${e.serviceTypeName ?? "Internal"} (internal)`}</TableCell>
              <TableCell>{formatMinutes(e.actualMinutes)}</TableCell>
              <TableCell>{e.isBillable ? formatMoney(e.chargedAmount) : "not billable"}</TableCell>
              <TableCell>
                <TimeStatusBadge status={e.status} />
              </TableCell>
              <TableCell className="text-right">
                {e.status === TimeEntryStatus.Confirmed && e.userId !== user?.id && (
                  <Button size="sm" variant="outline" disabled={approve.isPending} onClick={() => approve.mutate({ id: e.id })}>
                    <CheckCheck /> Approve
                  </Button>
                )}
              </TableCell>
            </TableRow>
          ))}
          {!entries.isPending && rows.length === 0 && (
            <TableRow>
              <TableCell colSpan={7} className="text-center text-muted-foreground">
                Nothing to approve in this period.
              </TableCell>
            </TableRow>
          )}
        </TableBody>
      </Table>
    </div>
  )
}

export default ApprovalsView
