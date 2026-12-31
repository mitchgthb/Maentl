import assert from "node:assert/strict"
import { test } from "node:test"
import { addDays, periods, weekStart } from "../src/lib/period.ts"

test("a week starts on Monday, also seen from a Sunday and across a new year", () => {
  assert.equal(weekStart("2026-12-28"), "2026-12-28") // a Monday
  assert.equal(weekStart("2027-01-03"), "2026-12-28") // the Sunday after it
  assert.equal(weekStart("2027-01-04"), "2027-01-04")
})

test("the days around both clock changes stay whole days", () => {
  assert.equal(addDays("2026-03-28", 1), "2026-03-29")
  assert.equal(addDays("2026-03-29", 1), "2026-03-30")
  assert.equal(weekStart("2026-10-25"), "2026-10-19")
})

test("the period buttons, on 1 January", () => {
  assert.deepEqual(periods(new Date(2027, 0, 1, 9)), {
    thisWeek: { from: "2026-12-28", to: "2027-01-01" },
    lastWeek: { from: "2026-12-21", to: "2026-12-27" },
    thisMonth: { from: "2027-01-01", to: "2027-01-01" },
    lastMonth: { from: "2026-12-01", to: "2026-12-31" },
  })
})
