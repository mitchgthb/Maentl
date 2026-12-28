import assert from "node:assert/strict"
import { test } from "node:test"
import { account, firmSettings, moved, reports, tabsFor, type Section } from "../src/lib/pages.ts"

// The same bundles as Enums/RolePermissions.cs, as far as the menus ask about them.
const roles: Record<string, string[]> = {
  employee: ["OwnWork"],
  lead: ["OwnWork", "ClientsEdit", "TimeView", "TimeApprove"],
  partner: ["OwnWork", "ClientsEdit", "ServicesEdit", "TimeView", "TimeApprove", "FirmTime", "TimeExport"],
  admin: ["UsersManage", "SettingsManage", "DevicesManage", "AuditView"],
}
const labels = (section: Section, role: string) => tabsFor(section, (p) => roles[role].includes(p)).map((t) => t.label)

test("each role sees only its own tabs", () => {
  const mine = ["Profile", "Security", "My devices", "My data and privacy", "My accuracy"]
  for (const role of ["employee", "lead", "partner"]) assert.deepEqual(labels(account, role), mine)
  assert.deepEqual(labels(account, "admin"), ["Profile", "Security", "My data and privacy"])

  assert.deepEqual(labels(reports, "employee"), [])
  assert.deepEqual(labels(reports, "lead"), ["Team week"])
  assert.deepEqual(labels(reports, "partner"), ["Firm overview", "Team week", "Pilot report", "Export"])
  assert.deepEqual(labels(reports, "admin"), [])

  assert.deepEqual(labels(firmSettings, "employee"), [])
  assert.deepEqual(labels(firmSettings, "lead"), [])
  assert.deepEqual(labels(firmSettings, "partner"), ["Services and rates"])
  assert.deepEqual(labels(firmSettings, "admin"), ["General", "People", "Teams", "Devices", "Services and rates", "Microsoft 365", "Audit log"])
})

test("every old address goes to a page that exists, and no address is used twice", () => {
  const paths = [account, reports, firmSettings].flatMap((s) => s.tabs.map((t) => t.path))
  assert.equal(new Set(paths).size, paths.length)
  for (const [from, to] of Object.entries(moved)) {
    assert.ok(paths.includes(to), `${from} goes to ${to}`)
    assert.ok(!paths.includes(from))
  }
})
