import type React from "react"
import { LaptopIcon, PuzzleIcon } from "@/components/icons"
import { DeviceKind, type DeviceResponse } from "@/api/generated/model"
import { Button } from "@/components/ui/button"
import { Badge } from "@/components/ui/field"
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table"
import { formatTime } from "@/lib/forms"
import { tr } from "@/lib/i18n"

export const DeviceTable: React.FC<{
  devices: DeviceResponse[]
  showOwner?: boolean
  onRevoke: (device: DeviceResponse) => void
  busy: boolean
}> = ({ devices, showOwner, onRevoke, busy }) => (
  <Table>
    <TableHeader>
      <TableRow>
        {showOwner && <TableHead>{tr("Colleague")}</TableHead>}
        <TableHead>{tr("Device")}</TableHead>
        <TableHead>{tr("Platform")}</TableHead>
        <TableHead>{tr("Paired")}</TableHead>
        <TableHead>{tr("Last seen")}</TableHead>
        <TableHead>{tr("Status")}</TableHead>
        <TableHead />
      </TableRow>
    </TableHeader>
    <TableBody>
      {devices.map((d) => (
        <TableRow key={d.id}>
          {showOwner && <TableCell>{d.userName ?? "—"}</TableCell>}
          <TableCell>
            <span className="flex items-center gap-2">
              {d.kind === DeviceKind.Desktop ? <LaptopIcon className="h-4 w-4" /> : <PuzzleIcon className="h-4 w-4" />}
              {d.name}
            </span>
          </TableCell>
          <TableCell>{d.platform ?? "—"}</TableCell>
          <TableCell>{formatTime(d.enrolledAt)}</TableCell>
          <TableCell>{formatTime(d.lastSeenAt)}</TableCell>
          <TableCell>
            {d.revokedAt ? (
              <span title={d.revokedBy ? tr("by {0}", d.revokedBy) : undefined}>
                <Badge tone="red">{tr("revoked {0}", formatTime(d.revokedAt))}</Badge>
              </span>
            ) : (
              <Badge tone="green">{tr("active")}</Badge>
            )}
          </TableCell>
          <TableCell className="text-right">
            {!d.revokedAt && (
              <Button size="sm" variant="outline" disabled={busy} onClick={() => onRevoke(d)}>
                {tr("Revoke")}
              </Button>
            )}
          </TableCell>
        </TableRow>
      ))}
      {devices.length === 0 && (
        <TableRow>
          <TableCell colSpan={showOwner ? 7 : 6} className="text-center text-muted-foreground">
            {tr("No devices paired yet.")}
          </TableCell>
        </TableRow>
      )}
    </TableBody>
  </Table>
)
