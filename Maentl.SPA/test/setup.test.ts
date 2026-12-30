import assert from "node:assert/strict"
import { test } from "node:test"
import type { FirmSetupResponse } from "../src/api/generated/model/index.ts"
import { firmSteps, firstDayDone, firstDaySteps, stepsLeft } from "../src/lib/setup.ts"

const empty: FirmSetupResponse = {
  people: 1, unusedInvitations: 0, hasPartner: false, teams: 0, services: 0, clients: 0, dossiers: 0, hasDevice: false, microsoft365: false,
}
const ready: FirmSetupResponse = { ...empty, hasPartner: true, services: 1, clients: 1, dossiers: 1, hasDevice: true }

test("a new firm has five steps to do, and none of the optional ones hold it up", () => {
  assert.equal(stepsLeft(firmSteps(empty)), 5)
  assert.equal(stepsLeft(firmSteps(ready)), 0)
  for (const missing of ["hasPartner", "services", "clients", "dossiers", "hasDevice"] as const)
    assert.equal(stepsLeft(firmSteps({ ...ready, [missing]: empty[missing] })), 1, missing)
})

test("how many invitations are unused is only said when it is known and not zero", () => {
  const people = (s: Partial<FirmSetupResponse>) => firmSteps({ ...empty, ...s }).find((step) => step.title.includes("colleagues"))?.now
  assert.equal(people({}), "1 person")
  assert.equal(people({ people: 4, unusedInvitations: 2 }), "4 people, 2 without a password yet")
  assert.equal(people({ people: 4, unusedInvitations: null }), "4 people")
})

test("the first day is over once someone captures and books", () => {
  const start = { desktop: false, browser: false, captured: false, booked: false }
  assert.equal(firstDayDone(start), false)
  assert.equal(firstDayDone({ ...start, booked: true }), false)
  assert.equal(firstDayDone({ ...start, desktop: true, captured: true }), false)
  assert.equal(firstDayDone({ ...start, browser: true, booked: true }), true)
  // What cannot be known gets no tick, whatever else is done.
  assert.equal(firstDaySteps({ desktop: true, browser: true, captured: true, booked: true })[0].done, undefined)
})
