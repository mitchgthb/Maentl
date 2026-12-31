import type { Permission } from "./roles"
import { tr } from "./i18n.ts"

/** One page of a section, shown as a tab. */
export interface Tab {
  path: string
  label: string
  /** Any one of these is enough. Left out: for everyone. */
  needs?: Permission[]
}

export interface Section {
  title: string
  path: string
  tabs: Tab[]
}

/** About the signed-in person. Opened with their name at the top right. */
export const account: Section = {
  title: tr("My account"),
  path: "/account",
  tabs: [
    { path: "/account/profile", label: tr("Profile") },
    { path: "/account/security", label: tr("Security") },
    { path: "/account/devices", label: tr("My devices"), needs: ["OwnWork"] },
    { path: "/account/data", label: tr("My data and privacy") },
    { path: "/account/accuracy", label: tr("My accuracy"), needs: ["OwnWork"] },
  ],
}

export const reports: Section = {
  title: tr("Reports"),
  path: "/reports",
  tabs: [
    { path: "/reports/firm-overview", label: tr("Firm overview"), needs: ["FirmTime"] },
    { path: "/reports/team-week", label: tr("Team week"), needs: ["TimeView"] },
    { path: "/reports/pilot", label: tr("Pilot report"), needs: ["FirmTime"] },
    { path: "/reports/export", label: tr("Export"), needs: ["TimeExport"] },
  ],
}

export const firmSettings: Section = {
  title: tr("Firm settings"),
  path: "/settings",
  tabs: [
    { path: "/settings/general", label: tr("General"), needs: ["SettingsManage"] },
    { path: "/settings/people", label: tr("People"), needs: ["UsersManage"] },
    { path: "/settings/teams", label: tr("Teams"), needs: ["UsersManage"] },
    { path: "/settings/devices", label: tr("Devices"), needs: ["DevicesManage"] },
    { path: "/settings/services", label: tr("Services and rates"), needs: ["ServicesEdit", "SettingsManage"] },
    { path: "/settings/microsoft365", label: "Microsoft 365", needs: ["SettingsManage"] },
    { path: "/settings/audit", label: tr("Audit log"), needs: ["AuditView"] },
  ],
}

/** Decides what to show, nothing more: the API checks the permission itself on every request. */
export const tabsFor = (section: Section, may: (permission: Permission) => boolean): Tab[] =>
  section.tabs.filter((tab) => !tab.needs || tab.needs.some(may))

/** Where pages were before the sections, for bookmarks and links in older messages. */
export const moved: Record<string, string> = {
  "/security": "/account/security",
  "/devices": "/account/devices",
  "/my-data": "/account/data",
  "/my-accuracy": "/account/accuracy",
  "/firm-overview": "/reports/firm-overview",
  "/team-week": "/reports/team-week",
  "/pilot-report": "/reports/pilot",
  "/export": "/reports/export",
  "/firm-settings": "/settings/general",
  "/people": "/settings/people",
  "/teams": "/settings/teams",
  "/firm-devices": "/settings/devices",
  "/audit": "/settings/audit",
}
