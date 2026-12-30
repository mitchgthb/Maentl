import type { FirmSetupResponse, MySetupResponse } from "../api/generated/model"
import type { Permission } from "./roles"

export interface SetupStep {
  title: string
  why: string
  /** The page where it is done. */
  path: string
  action: string
  /** Who can do it: this permission, or else the person named here does. */
  needs: Permission
  who: string
  /** Undefined: nothing to tick, only to look at. */
  done?: boolean
  /** The firm works without it. */
  optional?: boolean
  /** How far it is, in a few words. */
  now?: string
}

const count = (n: number, one: string, many: string) => `${n} ${n === 1 ? one : many}`

/** The steps for a new firm, in the order that works: a partner first, since only a partner sets services and rates. */
export const firmSteps = (s: FirmSetupResponse): SetupStep[] => [
  {
    title: "Check the firm settings",
    why: "How long captured activity is kept, which programs are never recorded, and on which sites the browser extension records the page. The standard settings work for most firms.",
    path: "/settings/general", action: "Look at the settings", needs: "SettingsManage", who: "A firm admin", optional: true,
  },
  {
    title: "Invite a partner",
    why: "Only a partner sets services and rates, and sees the time of the whole firm.",
    path: "/settings/people", action: "Invite people", needs: "UsersManage", who: "A firm admin", done: s.hasPartner,
  },
  {
    title: "Invite your colleagues",
    why: "Everyone gets their own link to choose a password. Pass it on yourself: Midiora sends no e-mail yet.",
    path: "/settings/people", action: "Invite people", needs: "UsersManage", who: "A firm admin", optional: true, done: s.people > 1,
    now: count(s.people, "person", "people") + (s.unusedInvitations ? `, ${s.unusedInvitations} without a password yet` : ""),
  },
  {
    title: "Make teams",
    why: "A team lead sees and approves the confirmed time of their team. Without teams, the partners do.",
    path: "/settings/teams", action: "Make a team", needs: "UsersManage", who: "A firm admin", optional: true, done: s.teams > 0,
    now: count(s.teams, "team", "teams"),
  },
  {
    title: "Add services and rates",
    why: "What the firm does, such as a tax return, with its standard time and price. Every dossier needs one.",
    path: "/settings/services", action: "Add services", needs: "ServicesEdit", who: "A partner", done: s.services > 0,
    now: count(s.services, "service", "services"),
  },
  {
    title: "Add your clients",
    why: "Import them from Excel or CSV, or type them in. Client numbers, domains and folders help Midiora recognise the work.",
    path: "/clients", action: "Add clients", needs: "ClientsEdit", who: "A partner, team lead or assistant", done: s.clients > 0,
    now: count(s.clients, "client", "clients"),
  },
  {
    title: "Open dossiers",
    why: "Time is booked on a dossier: one client, one service, one year.",
    path: "/dossiers", action: "Open a dossier", needs: "ClientsEdit", who: "A partner, team lead or assistant", done: s.dossiers > 0,
    now: count(s.dossiers, "dossier", "dossiers"),
  },
  {
    title: "Connect the first computer",
    why: "Everyone connects their own, so nobody else can switch it on for them. Their inbox shows them how.",
    path: "/account/devices", action: "Connect mine", needs: "OwnWork", who: "Everyone who does client work", done: s.hasDevice,
  },
  {
    title: "Switch on Microsoft 365",
    why: "For suggestions from calendars and sent mail. Each person then chooses for themselves whether to connect.",
    path: "/settings/microsoft365", action: "Look at Microsoft 365", needs: "SettingsManage", who: "A firm admin", optional: true, done: s.microsoft365,
  },
]

/** How many steps the firm cannot do without are still open. */
export const stepsLeft = (steps: SetupStep[]): number => steps.filter((step) => !step.optional && !step.done).length

export interface FirstDayStep {
  title: string
  why: string
  path?: string
  /** Undefined: nothing to tick, only to read. */
  done?: boolean
}

export const firstDaySteps = (s: MySetupResponse): FirstDayStep[] => [
  {
    title: "Read what Midiora records",
    why: "Only you see your captured activity. You can delete it or pause at any time.",
    path: "/account/data",
  },
  {
    title: "Connect your computer",
    why: "Install the desktop app you got from your firm, and pair it with a code.",
    path: "/account/devices", done: s.desktop,
  },
  {
    title: "Connect your browser",
    why: "The same for the browser extension. It records details on your firm's business sites only.",
    path: "/account/devices", done: s.browser,
  },
  { title: "Work for a while", why: "What you did appears here as suggestions, within minutes.", done: s.captured },
  { title: "Confirm your first time", why: "Check the client and the minutes, then choose Confirm. Nothing is booked before that.", done: s.booked },
]

/** Someone who captures and books has found their way. */
export const firstDayDone = (s: MySetupResponse): boolean => s.booked && (s.captured || s.desktop || s.browser)
