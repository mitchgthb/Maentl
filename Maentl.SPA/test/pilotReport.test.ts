import assert from "node:assert/strict"
import { test } from "node:test"
import { addUp, bySource, decided } from "../src/lib/pilotReport.ts"

const counts = (source: "Total" | "Mail" | "Other", unchanged: number, clientMissing: number) => ({
  source, people: 5, unchanged, timeChanged: 1, dossierMissing: 1, dossierChanged: 1, clientMissing, clientChanged: 1, split: 1, notWork: 1,
  suggestedMinutes: 100, bookedMinutes: 90, correctedMinutes: 10, noClientMinutes: 5, open: 2, days: 10, daysFinished: 8,
})

test("decided counts every outcome once, and not what is still open", () => {
  assert.equal(decided(counts("Total", 10, 4)), 20)
})

test("weeks are added up, in total and per source", () => {
  const weeks = [
    { monday: "2026-01-05", total: counts("Total", 10, 4), sources: [counts("Mail", 3, 0), counts("Other", 7, 4)] },
    { monday: "2026-01-12", total: null, sources: [] },
    { monday: "2026-01-19", total: counts("Total", 6, 0), sources: [counts("Mail", 2, 1)] },
  ]
  const total = addUp(weeks.flatMap((w) => (w.total ? [w.total] : [])))
  assert.deepEqual([total.unchanged, total.clientMissing, total.days, total.daysFinished], [16, 4, 20, 16])
  assert.ok(!("people" in total))
  assert.deepEqual(bySource(weeks).map((s) => [s.source, s.totals.unchanged]), [["Mail", 5], ["Other", 7]])
  assert.equal(decided(addUp([])), 0)
})
