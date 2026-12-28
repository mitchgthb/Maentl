import type { Permission } from "./roles"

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
  title: "My account",
  path: "/account",
  tabs: [
    { path: "/account/profile", label: "Profile" },
    { path: "/account/security", label: "Security" },
    { path: "/account/devices", label: "My devices", needs: ["OwnWork"] },
    { path: "/account/data", label: "My data and privacy" },
    { path: "/account/accuracy", label: "My accuracy", needs: ["OwnWork"] },
  ],
}

export const reports: Section = {
  title: "Reports",
  path: "/reports",
  tabs: [
    { path: "/reports/firm-overview", label: "Firm overview", needs: ["FirmTime"] },
    { path: "/reports/team-week", label: "Team week", needs: ["TimeView"] },
    { path: "/reports/pilot", label: "Pilot report", needs: ["FirmTime"] },
    { path: "/reports/export", label: "Export", needs: ["TimeExport"] },
  ],
}

export const firmSettings: Section = {
  title: "Firm settings",
  path: "/settings",
  tabs: [
    { path: "/settings/general", label: "General", needs: ["SettingsManage"] },
    { path: "/settings/people", label: "People", needs: ["UsersManage"] },
    { path: "/settings/teams", label: "Teams", needs: ["UsersManage"] },
    { path: "/settings/devices", label: "Devices", needs: ["DevicesManage"] },
    { path: "/settings/services", label: "Services and rates", needs: ["ServicesEdit", "SettingsManage"] },
    { path: "/settings/microsoft365", label: "Microsoft 365", needs: ["SettingsManage"] },
    { path: "/settings/audit", label: "Audit log", needs: ["AuditView"] },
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
