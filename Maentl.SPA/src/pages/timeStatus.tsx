import { TimeEntryStatus } from "@/api/generated/model"
import { Badge } from "@/components/ui/field"

const tones = {
  [TimeEntryStatus.Draft]: "neutral",
  [TimeEntryStatus.Confirmed]: "blue",
  [TimeEntryStatus.Approved]: "green",
  [TimeEntryStatus.Exported]: "amber",
} as const

export const TimeStatusBadge: React.FC<{ status: TimeEntryStatus }> = ({ status }) => (
  <Badge tone={tones[status]}>{status}</Badge>
)
