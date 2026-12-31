import type { AuditEventResponse } from "@/api/generated/model"
import { roleLabel } from "@/lib/roles"
import { tr } from "./i18n.ts"

/** The kinds of records in the log, by the name the API uses. */
export const auditTypes: Record<string, string> = {
  User: tr("Person"),
  Invitation: tr("Invitation"),
  Passkey: tr("Passkey"),
  Team: tr("Team"),
  TeamMember: tr("Team member"),
  Device: tr("Device"),
  Tenant: tr("Firm settings"),
  MicrosoftDirectory: tr("Microsoft 365 for the firm"),
  MicrosoftConnection: tr("Microsoft 365 connection"),
  AuditExport: tr("Audit log export"),
  Client: tr("Client"),
  ClientContact: tr("Client contact"),
  Dossier: tr("Dossier"),
  ServiceType: tr("Service"),
  ServicePrice: tr("Service price"),
  TimeEntry: tr("Time entry"),
  TimeExport: tr("Time export"),
  TimeSelfApproval: tr("Own time approved"),
  Restore: tr("Restore from a backup"),
  ActivityEvent: tr("Captured activity"),
}

const actions: Record<string, string> = { Created: "{0} created", Updated: "{0} updated", Deleted: "{0} deleted" }

/** Changes Midiora makes by itself, by the name the server gives them. */
const automatic: Record<string, string> = {
  system: tr("Midiora, by itself"),
  "system:operator": tr("Midiora, server management"),
  "system:retention": tr("Midiora, daily clean-up"),
  "system:pilot-report": tr("Midiora, pilot report"),
  "system:audit": tr("Midiora, log check"),
}

/** Who did it: an e-mail address, or Midiora. */
export const actorName = (actor: string | null): string => (actor === null ? "Midiora" : (automatic[actor] ?? actor))

/** The action by itself, for the exported file. */
const actionNames: Record<string, string> = { Created: tr("created"), Updated: tr("updated"), Deleted: tr("deleted") }
export const actionName = (action: string): string => actionNames[action] ?? action

type Values = Record<string, unknown>

const parse = (json: string | null): Values => {
  if (!json) return {}
  try {
    const value: unknown = JSON.parse(json)
    return typeof value === "object" && value !== null && !Array.isArray(value) ? (value as Values) : {}
  } catch {
    return {}
  }
}

const same = (a: unknown, b: unknown) => JSON.stringify(a) === JSON.stringify(b)

export interface AuditLine {
  what: string
  /** Whom or what it is about; empty when the type says enough. */
  record: string
  changes: { field: string; before: string; after: string }[]
}

/** Puts one event in words. `names` turns the id of a person or team into their name. */
export const describeAudit = (e: AuditEventResponse, names: ReadonlyMap<string, string>): AuditLine => {
  const before = parse(e.before)
  const after = parse(e.after)
  const all = { ...before, ...after }

  const show = (value: unknown): string => {
    if (value === null || value === undefined || value === "") return "—"
    if (typeof value === "boolean") return value ? tr("yes") : tr("no")
    if (Array.isArray(value)) return value.map(show).join(", ") || "—"
    if (typeof value === "object") return JSON.stringify(value)
    const text = String(value)
    return names.get(text) ?? (text === "off" ? tr("off") : text)
  }
  const read = (key: string, value: unknown) =>
    key === "Roles" && Array.isArray(value) ? value.map((r) => roleLabel(String(r))).join(", ") : show(value)

  const changes = Object.keys(all)
    .filter((key) => !same(before[key], after[key]))
    .map((key) => ({
      field: tr(key.replace(/([a-z])([A-Z])/g, "$1 $2")),
      before: read(key, before[key]),
      after: read(key, after[key]),
    }))

  const changed = (key: string) => e.action === "Updated" && key in after && !same(before[key], after[key])
  let what = tr(actions[e.action] ?? `{0} ${e.action.toLowerCase()}`, auditTypes[e.entityType] ?? e.entityType)
  if (e.entityType === "User" && changed("IsActive")) what = after.IsActive ? tr("Person reactivated") : tr("Person deactivated")
  else if (e.entityType === "User" && changed("Roles")) what = tr("Roles changed")
  else if (e.entityType === "User" && changed("TwoFactorEnabled")) what = after.TwoFactorEnabled ? tr("MFA set up") : tr("MFA reset")
  else if (e.entityType === "User" && changed("HasPassword")) what = tr("First password set")
  else if (e.entityType === "Device" && changed("RevokedAt")) what = tr("Device revoked")
  else if (e.entityType === "MicrosoftDirectory") what = e.action === "Deleted" ? tr("Microsoft 365 switched off for the firm") : tr("Microsoft 365 switched on for the firm")
  else if (e.entityType === "MicrosoftConnection") what = e.action === "Deleted" ? tr("Microsoft 365 disconnected") : tr("Microsoft 365 connected")
  else if (e.entityType === "Tenant" && e.action === "Created") what = tr("Firm created")
  else if (e.entityType === "AuditExport") what = tr("Audit log exported")
  else if (e.entityType === "TimeExport") what = tr("Approved time exported")
  else if (e.entityType === "TimeSelfApproval") what = tr("Partner approved their own time")

  else if (e.entityType === "Restore") what = tr("Midiora was restored from a backup")

  const person = typeof all.UserId === "string" ? names.get(all.UserId) : undefined
  const own = all.DisplayName ?? all.Name ?? all.Title
  const label = [person, names.get(e.entityId) ?? (typeof own === "string" ? own : undefined)].filter(Boolean).join(" · ")
  const speaksForItself = ["Tenant", "MicrosoftDirectory", "AuditExport", "TimeExport", "TimeSelfApproval", "Restore"].includes(e.entityType)
  return { what, record: label || (speaksForItself ? "" : e.entityId.slice(0, 8)), changes }
}
