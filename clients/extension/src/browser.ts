/** The extension API: `browser` in Firefox, `chrome` in Chrome and Edge. Both return promises in MV3. */
export const ext: WebExt.Api = (typeof browser !== "undefined" ? browser : chrome) as WebExt.Api

/** Messages from the popup to the background, and what each answers. */
export type Message =
  | { type: "status" }
  | { type: "pair"; server: string; code: string }
  // Sent just before the permission prompt: Firefox closes the popup for the prompt, so the
  // background finishes the pairing itself once the permission is granted.
  | { type: "pair-pending"; server: string; code: string }
  | { type: "pause"; minutes: number | null }
  | { type: "resume" }
  | { type: "remove"; contentHash: string }
  | { type: "unpair" }
  | { type: "sync" }

export type TrackingStatus = "not-paired" | "tracking" | "paused" | "offline"

export interface TodayItem {
  contentHash: string
  title: string | null
  reference: string | null
  startedAt: string
  endedAt: string
  sent: boolean
}

export interface Status {
  status: TrackingStatus
  userEmail: string | null
  server: string | null
  pausedUntil: number | null // -1: until resumed
  /** Paused in the web app: it is resumed there. */
  pausedInWeb: boolean
  lastSync: number | null
  lastError: string | null
  today: TodayItem[]
  businessSites: string[]
}

export type Reply = { ok: true; status: Status } | { ok: false; error: string; status?: Status }
