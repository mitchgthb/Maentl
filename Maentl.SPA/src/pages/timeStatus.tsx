import { TimeEntryStatus, type TimeEntryResponse } from "@/api/generated/model"
import { Badge } from "@/components/ui/field"
import { formatTime } from "@/lib/forms"
import { tr } from "@/lib/i18n"

const tones = {
  [TimeEntryStatus.Draft]: "neutral",
  [TimeEntryStatus.Confirmed]: "blue",
  [TimeEntryStatus.Approved]: "green",
  [TimeEntryStatus.Exported]: "navy",
  [TimeEntryStatus.Returned]: "red",
} as const

export const TimeStatusBadge: React.FC<{ status: TimeEntryStatus }> = ({ status }) => (
  <Badge tone={tones[status]}>{tr(status)}</Badge>
)

/** Who decided what about an entry, for its owner and its approver alike. */
export const TimeHistory: React.FC<{ entry: TimeEntryResponse }> = ({ entry: e }) => (
  <div className="mt-1 space-y-0.5 text-xs text-muted-foreground">
    {e.returnNote && (
      <p className="whitespace-pre-line break-words">
        {tr("{0} returned it on {1}: {2}", e.returnedBy ?? tr("Someone"), formatTime(e.returnedAt), e.returnNote)}
      </p>
    )}
    {e.approvedAt && (
      <p>
        {tr("Approved by {0} on {1}", e.approvedBy ?? tr("someone"), formatTime(e.approvedAt))}
      </p>
    )}
    {e.exportedAt && (
      <p>
        {tr("Exported by {0} on {1}", e.exportedBy ?? tr("someone"), formatTime(e.exportedAt))}
      </p>
    )}
  </div>
)
