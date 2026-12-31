import type { FirmSetupResponse, MySetupResponse } from "../api/generated/model"
import type { Permission } from "./roles"
import { tr } from "./i18n.ts"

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
    title: tr("Check the firm settings"),
    why: tr("How long captured activity is kept, which programs are never recorded, and on which sites the browser extension records the page. The standard settings work for most firms."),
    path: "/settings/general", action: tr("Look at the settings"), needs: "SettingsManage", who: tr("A firm admin"), optional: true,
  },
  {
    title: tr("Invite a partner"),
    why: tr("Only a partner sets services and rates, and sees the time of the whole firm."),
    path: "/settings/people", action: tr("Invite people"), needs: "UsersManage", who: tr("A firm admin"), done: s.hasPartner,
  },
  {
    title: tr("Invite your colleagues"),
    why: tr("Everyone gets their own link to choose a password. Pass it on yourself: Midiora sends no e-mail yet."),
    path: "/settings/people", action: tr("Invite people"), needs: "UsersManage", who: tr("A firm admin"), optional: true, done: s.people > 1,
    now: count(s.people, tr("person"), tr("people")) + (s.unusedInvitations ? tr(", {0} without a password yet", s.unusedInvitations) : ""),
  },
  {
    title: tr("Make teams"),
    why: tr("A team lead sees and approves the confirmed time of their team. Without teams, the partners do."),
    path: "/settings/teams", action: tr("Make a team"), needs: "UsersManage", who: tr("A firm admin"), optional: true, done: s.teams > 0,
    now: count(s.teams, tr("team"), tr("teams")),
  },
  {
    title: tr("Add services and rates"),
    why: tr("What the firm does, such as a tax return, with its standard time and price. Every dossier needs one."),
    path: "/settings/services", action: tr("Add services"), needs: "ServicesEdit", who: tr("A partner"), done: s.services > 0,
    now: count(s.services, tr("service"), tr("services")),
  },
  {
    title: tr("Add your clients"),
    why: tr("Import them from Excel or CSV, or type them in. Client numbers, domains and folders help Midiora recognise the work."),
    path: "/clients", action: tr("Add clients"), needs: "ClientsEdit", who: tr("A partner, team lead or assistant"), done: s.clients > 0,
    now: count(s.clients, tr("client"), tr("clients")),
  },
  {
    title: tr("Open dossiers"),
    why: tr("Time is booked on a dossier: one client, one service, one year."),
    path: "/dossiers", action: tr("Open a dossier"), needs: "ClientsEdit", who: tr("A partner, team lead or assistant"), done: s.dossiers > 0,
    now: count(s.dossiers, tr("dossier"), tr("dossiers")),
  },
  {
    title: tr("Connect the first computer"),
    why: tr("Everyone connects their own, so nobody else can switch it on for them. Their inbox shows them how."),
    path: "/account/devices", action: tr("Connect mine"), needs: "OwnWork", who: tr("Everyone who does client work"), done: s.hasDevice,
  },
  {
    title: tr("Switch on Microsoft 365"),
    why: tr("For suggestions from calendars and sent mail. Each person then chooses for themselves whether to connect."),
    path: "/settings/microsoft365", action: tr("Look at Microsoft 365"), needs: "SettingsManage", who: tr("A firm admin"), optional: true, done: s.microsoft365,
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
    title: tr("Read what Midiora records"),
    why: tr("Only you see your captured activity. You can delete it or pause at any time."),
    path: "/account/data",
  },
  {
    title: tr("Connect your computer"),
    why: tr("Install the desktop app you got from your firm, and pair it with a code."),
    path: "/account/devices", done: s.desktop,
  },
  {
    title: tr("Connect your browser"),
    why: tr("The same for the browser extension. It records details on your firm's business sites only."),
    path: "/account/devices", done: s.browser,
  },
  { title: tr("Work for a while"), why: tr("What you did appears here as suggestions, within minutes."), done: s.captured },
  { title: tr("Confirm your first time"), why: tr("Check the client and the minutes, then choose Confirm. Nothing is booked before that."), done: s.booked },
]

/** Someone who captures and books has found their way. */
export const firstDayDone = (s: MySetupResponse): boolean => s.booked && (s.captured || s.desktop || s.browser)
