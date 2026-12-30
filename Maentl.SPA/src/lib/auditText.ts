import type { AuditEventResponse } from "@/api/generated/model"
import { roleLabel } from "@/lib/roles"

/** The kinds of records in the log, by the name the API uses. */
export const auditTypes: Record<string, string> = {
  User: "Person",
  Invitation: "Invitation",
  Passkey: "Passkey",
  Team: "Team",
  TeamMember: "Team member",
  Device: "Device",
  Tenant: "Firm settings",
  MicrosoftDirectory: "Microsoft 365 for the firm",
  MicrosoftConnection: "Microsoft 365 connection",
  AuditExport: "Audit log export",
  Client: "Client",
  ClientContact: "Client contact",
  Dossier: "Dossier",
  ServiceType: "Service",
  ServicePrice: "Service price",
  TimeEntry: "Time entry",
  TimeExport: "Time export",
  TimeSelfApproval: "Own time approved",
  Restore: "Restore from a backup",
}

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
    if (typeof value === "boolean") return value ? "yes" : "no"
    if (Array.isArray(value)) return value.map(show).join(", ") || "—"
    if (typeof value === "object") return JSON.stringify(value)
    const text = String(value)
    return names.get(text) ?? text
  }
  const read = (key: string, value: unknown) =>
    key === "Roles" && Array.isArray(value) ? value.map((r) => roleLabel(String(r))).join(", ") : show(value)

  const changes = Object.keys(all)
    .filter((key) => !same(before[key], after[key]))
    .map((key) => ({
      field: key.replace(/([a-z])([A-Z])/g, "$1 $2"),
      before: read(key, before[key]),
      after: read(key, after[key]),
    }))

  const changed = (key: string) => e.action === "Updated" && key in after && !same(before[key], after[key])
  let what = `${auditTypes[e.entityType] ?? e.entityType} ${e.action.toLowerCase()}`
  if (e.entityType === "User" && changed("IsActive")) what = after.IsActive ? "Person reactivated" : "Person deactivated"
  else if (e.entityType === "User" && changed("Roles")) what = "Roles changed"
  else if (e.entityType === "User" && changed("TwoFactorEnabled")) what = after.TwoFactorEnabled ? "MFA set up" : "MFA reset"
  else if (e.entityType === "User" && changed("HasPassword")) what = "First password set"
  else if (e.entityType === "Device" && changed("RevokedAt")) what = "Device revoked"
  else if (e.entityType === "MicrosoftDirectory") what = `Microsoft 365 switched ${e.action === "Deleted" ? "off" : "on"} for the firm`
  else if (e.entityType === "MicrosoftConnection") what = e.action === "Deleted" ? "Microsoft 365 disconnected" : "Microsoft 365 connected"
  else if (e.entityType === "Tenant" && e.action === "Created") what = "Firm created"
  else if (e.entityType === "AuditExport") what = "Audit log exported"
  else if (e.entityType === "TimeExport") what = "Approved time exported"
  else if (e.entityType === "TimeSelfApproval") what = "Partner approved their own time"

  else if (e.entityType === "Restore") what = "Midiora was restored from a backup"

  const person = typeof all.UserId === "string" ? names.get(all.UserId) : undefined
  const own = all.DisplayName ?? all.Name ?? all.Title
  const label = [person, names.get(e.entityId) ?? (typeof own === "string" ? own : undefined)].filter(Boolean).join(" · ")
  const speaksForItself = ["Tenant", "MicrosoftDirectory", "AuditExport", "TimeExport", "TimeSelfApproval", "Restore"].includes(e.entityType)
  return { what, record: label || (speaksForItself ? "" : e.entityId.slice(0, 8)), changes }
}
