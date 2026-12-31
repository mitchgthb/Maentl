import type React from "react"
import { CalendarIcon, ComputerIcon, DocumentIcon, GlobeIcon, MailIcon, PencilIcon, SpreadsheetIcon, TelephoneIcon, type Icon } from "@/components/icons"
import { ActivitySource, type SuggestionActivity } from "@/api/generated/model"
import { tr } from "@/lib/i18n"

const sources: Record<ActivitySource, [Icon, string]> = {
  [ActivitySource.Desktop]: [ComputerIcon, tr("Computer")],
  [ActivitySource.Browser]: [GlobeIcon, tr("Website")],
  [ActivitySource.Mail]: [MailIcon, tr("Mail")],
  [ActivitySource.Calendar]: [CalendarIcon, tr("Meeting")],
  [ActivitySource.Call]: [TelephoneIcon, tr("Call")],
  [ActivitySource.Manual]: [PencilIcon, tr("Added by hand")],
}
/** Programs people know by their own icon, by a part of the program's name. */
const programs: [string, Icon, string][] = [
  ["excel", SpreadsheetIcon, tr("Spreadsheet")],
  ["winword", DocumentIcon, tr("Document")],
  ["acro", DocumentIcon, tr("Document")],
  ["outlook", MailIcon, tr("Mail")],
]

/** What kind of work a suggestion mostly was, at a glance: the kind that took the longest. */
const WorkIcon: React.FC<{ activities: SuggestionActivity[] }> = ({ activities }) => {
  if (activities.length === 0) return null
  const longest = activities.reduce((a, b) => (b.minutes > a.minutes ? b : a))
  const app = longest.source === ActivitySource.Desktop ? (longest.app ?? "").toLowerCase() : ""
  const program = programs.find(([name]) => app.includes(name))
  const [Icon, label] = program ? [program[1], program[2]] : sources[longest.source]
  return (
    <span title={label} className="flex h-9 w-9 shrink-0 items-center justify-center rounded-lg bg-blue-100 text-blue-700">
      <Icon aria-hidden className="h-5 w-5" />
      <span className="sr-only">{label}</span>
    </span>
  )
}

export default WorkIcon
