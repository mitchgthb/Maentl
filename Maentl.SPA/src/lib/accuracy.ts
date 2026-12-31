import type { ActivitySource, SuggestionOutcome } from "@/api/generated/model"
import { tr } from "./i18n.ts"

type Tone = "neutral" | "blue" | "green" | "amber" | "red"

/** What the user made of a suggestion, in words. The order is the order on the page: the worst first. */
export const outcomes: Record<SuggestionOutcome, { label: string; tone: Tone }> = {
  ClientChanged: { label: tr("Wrong client"), tone: "red" },
  NotWork: { label: tr("Not work"), tone: "red" },
  ClientMissing: { label: tr("No client found"), tone: "amber" },
  DossierChanged: { label: tr("Wrong dossier"), tone: "amber" },
  DossierMissing: { label: tr("No dossier found"), tone: "amber" },
  Split: { label: tr("Split by you"), tone: "amber" },
  TimeChanged: { label: tr("Other time"), tone: "amber" },
  Unchanged: { label: tr("Right"), tone: "green" },
  Open: { label: tr("Not decided yet"), tone: "neutral" },
}

export const sourceNames: Record<ActivitySource, string> = {
  Desktop: tr("Tray app"),
  Browser: tr("Browser extension"),
  Mail: tr("Sent mail"),
  Calendar: tr("Calendar"),
  Call: tr("Call"),
  Manual: tr("By hand"),
}

/** Notes are rounded and written by hand: a few minutes off is not a mistake of Midiora. */
export const slack = 5
