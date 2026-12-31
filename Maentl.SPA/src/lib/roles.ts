import { UserRole } from "@/api/generated/model"
import type { SessionUser } from "@/services/authService"
import { tr } from "./i18n.ts"

/** The server's permissions (Enums/Permission.cs) that the web app asks about. */
export type Permission =
  | "OwnWork"
  | "ClientsEdit"
  | "ServicesEdit"
  | "TimeView"
  | "TimeApprove"
  | "FirmTime"
  | "TimeExport"
  | "UsersManage"
  | "SettingsManage"
  | "DevicesManage"
  | "AuditView"

/** Decides what to show, nothing more: the API checks the permission itself on every request. */
export const can = (user: SessionUser | null, permission: Permission): boolean =>
  user?.permissions.includes(permission) ?? false

/** The first page this person can use: the inbox, or People for someone who only configures. */
export const homePath = (user: SessionUser | null): string => (can(user, "OwnWork") ? "/inbox" : can(user, "UsersManage") ? "/settings/people" : "/account/profile")

/** The roles as people know them, and what each one adds. The names in the API are older. */
export const roleInfo: { role: UserRole; label: string; adds: string }[] = [
  { role: UserRole.Consultant, label: tr("Employee"), adds: tr("does client work and keeps their own time") },
  { role: UserRole.Assistant, label: tr("Assistant"), adds: tr("own time, and keeps clients and dossiers up to date") },
  { role: UserRole.Manager, label: tr("Team lead"), adds: tr("sees and approves the confirmed time of teams they lead") },
  { role: UserRole.Partner, label: tr("Partner"), adds: tr("services and rates, confirmed time of the whole firm, and exporting it") },
  { role: UserRole.Admin, label: tr("Firm admin"), adds: tr("people, teams, devices, settings and audit log; nobody's time") },
]

export const roleLabel = (role: string): string => roleInfo.find((r) => r.role === role)?.label ?? role

/** Roles that may lead a team. */
export const canLead = (roles: readonly string[]): boolean => roles.includes(UserRole.Manager) || roles.includes(UserRole.Partner)
