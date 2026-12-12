import type { SessionUser } from "@/services/authService"

/** The server's permissions (Enums/Permission.cs) that the web app asks about. */
export type Permission =
  | "OwnWork"
  | "ClientsEdit"
  | "ServicesEdit"
  | "TimeView"
  | "TimeApprove"
  | "UsersManage"
  | "SettingsManage"
  | "DevicesManage"
  | "AuditView"

/** Decides what to show, nothing more: the API checks the permission itself on every request. */
export const can = (user: SessionUser | null, permission: Permission): boolean =>
  user?.permissions.includes(permission) ?? false

/** The first page this person can use: the inbox, or Devices for someone who only configures. */
export const homePath = (user: SessionUser | null): string => (can(user, "OwnWork") ? "/inbox" : "/devices")
