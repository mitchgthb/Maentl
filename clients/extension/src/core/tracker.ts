import { clean } from "./redact.ts"
import { fromText, normalize } from "./signals.ts"
import { isBusinessSite, pageAddress, withoutQuery } from "./sites.ts"

// Turns "which page is in front right now" into work blocks, the same shape as the desktop
// app's: one block per page while the browser has focus and the user is active, 3 seconds to
// 30 minutes long. Pure functions over a small state, so the background can keep that state in
// session storage (an MV3 background can be stopped at any moment) and tests can drive it.

export const MIN_BLOCK_MS = 3_000
export const MAX_BLOCK_MS = 30 * 60_000
/** Longer than this without any event or alarm means the background was asleep (browser closed, laptop lid shut). */
export const GAP_MS = 150_000
export const OTHER_BROWSING = "Other browsing"

/** The tab in front of a focused window, as the browser reports it. */
export interface Page {
  url?: string
  title?: string
  incognito: boolean
}

/** What a block records. Business sites: title and address. Every other site: only "Other browsing". */
export interface PageInfo {
  title: string | null
  reference: string | null
  signals: string[]
}

export interface Block extends PageInfo {
  startedAt: number
  endedAt: number
}

export interface TrackerState {
  current: (PageInfo & { startedAt: number; lastSeen: number }) | null
}

export const emptyState = (): TrackerState => ({ current: null })

/** What would be recorded for this page; null when nothing may be (private window, browser page). */
export function describe(page: Page | null, domains: readonly string[]): PageInfo | null {
  if (!page || page.incognito) return null
  const address = pageAddress(page.url)
  if (!address) return null
  if (!isBusinessSite(address.host, domains)) return { title: OTHER_BROWSING, reference: null, signals: [] }
  const title = clean(withoutQuery(page.title), 500)
  return { title, reference: address.reference, signals: normalize(fromText(title)) }
}

const same = (a: PageInfo, b: PageInfo) => a.title === b.title && a.reference === b.reference

/**
 * Feed the page in front (null: nothing to record: browser not focused, idle, locked, paused).
 * Returns the new state and the blocks that ended.
 */
export function observe(state: TrackerState, page: PageInfo | null, now: number): { state: TrackerState; finished: Block[] } {
  const finished: Block[] = []
  let current = state.current

  if (current) {
    const asleep = now - current.lastSeen > GAP_MS
    const end = asleep ? current.lastSeen : now
    const keep = !asleep && page !== null && same(current, page) && end - current.startedAt < MAX_BLOCK_MS
    if (keep) {
      return { state: { current: { ...current, lastSeen: now } }, finished }
    }
    if (end - current.startedAt >= MIN_BLOCK_MS) {
      finished.push({ title: current.title, reference: current.reference, signals: current.signals, startedAt: current.startedAt, endedAt: end })
    }
    current = null
  }

  if (page) current = { ...page, startedAt: now, lastSeen: now }
  return { state: { current }, finished }
}
