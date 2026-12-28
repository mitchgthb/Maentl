import type { ActivitySource, SuggestionOutcome } from "@/api/generated/model"

type Tone = "neutral" | "blue" | "green" | "amber" | "red"

/** What the user made of a suggestion, in words. The order is the order on the page: the worst first. */
export const outcomes: Record<SuggestionOutcome, { label: string; tone: Tone }> = {
  ClientChanged: { label: "Wrong client", tone: "red" },
  NotWork: { label: "Not work", tone: "red" },
  ClientMissing: { label: "No client found", tone: "amber" },
  DossierChanged: { label: "Wrong dossier", tone: "amber" },
  DossierMissing: { label: "No dossier found", tone: "amber" },
  Split: { label: "Split by you", tone: "amber" },
  TimeChanged: { label: "Other time", tone: "amber" },
  Unchanged: { label: "Right", tone: "green" },
  Open: { label: "Not decided yet", tone: "neutral" },
}

export const sourceNames: Record<ActivitySource, string> = {
  Desktop: "Tray app",
  Browser: "Browser extension",
  Mail: "Sent mail",
  Calendar: "Calendar",
  Call: "Call",
  Manual: "By hand",
}

/** Notes are rounded and written by hand: a few minutes off is not a mistake of Midiora. */
export const slack = 5
