import { TimeEntryStatus, type TimeEntryResponse } from "@/api/generated/model"
import { Badge } from "@/components/ui/field"
import { formatTime } from "@/lib/forms"

const tones = {
  [TimeEntryStatus.Draft]: "neutral",
  [TimeEntryStatus.Confirmed]: "blue",
  [TimeEntryStatus.Approved]: "green",
  [TimeEntryStatus.Exported]: "amber",
  [TimeEntryStatus.Returned]: "red",
} as const

export const TimeStatusBadge: React.FC<{ status: TimeEntryStatus }> = ({ status }) => (
  <Badge tone={tones[status]}>{status}</Badge>
)

/** Who decided what about an entry, for its owner and its approver alike. */
export const TimeHistory: React.FC<{ entry: TimeEntryResponse }> = ({ entry: e }) => (
  <div className="mt-1 space-y-0.5 text-xs text-muted-foreground">
    {e.returnNote && (
      <p className="whitespace-pre-line break-words">
        {e.returnedBy ?? "Someone"} returned it on {formatTime(e.returnedAt)}: {e.returnNote}
      </p>
    )}
    {e.approvedAt && (
      <p>
        Approved by {e.approvedBy ?? "someone"} on {formatTime(e.approvedAt)}
      </p>
    )}
    {e.exportedAt && (
      <p>
        Exported by {e.exportedBy ?? "someone"} on {formatTime(e.exportedAt)}
      </p>
    )}
  </div>
)
