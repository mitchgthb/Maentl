import type { PilotCounts, PilotWeek } from "@/api/generated/model"

export type Totals = Omit<PilotCounts, "source" | "people">

const keys = [
  "unchanged", "timeChanged", "dossierMissing", "dossierChanged", "clientMissing", "clientChanged", "split", "notWork",
  "suggestedMinutes", "bookedMinutes", "correctedMinutes", "noClientMinutes", "open", "days", "daysFinished",
] as const satisfies readonly (keyof Totals)[]

/** Suggestions people decided on, whatever they decided. */
export const decided = (c: Totals): number =>
  c.unchanged + c.timeChanged + c.dossierMissing + c.dossierChanged + c.clientMissing + c.clientChanged + c.split + c.notWork

/** All counts together. How many people it was cannot be added up: the same person counts every week. */
export const addUp = (counts: readonly Totals[]): Totals =>
  Object.fromEntries(keys.map((key) => [key, counts.reduce((sum, c) => sum + c[key], 0)])) as Totals

/** The sources of several weeks, added up per source. */
export const bySource = (weeks: readonly PilotWeek[]): { source: PilotCounts["source"]; totals: Totals }[] => {
  const all = weeks.flatMap((w) => w.sources)
  return [...new Set(all.map((c) => c.source))].map((source) => ({ source, totals: addUp(all.filter((c) => c.source === source)) }))
}
