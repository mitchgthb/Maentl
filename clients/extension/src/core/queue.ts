import { ApiError, type ActivityRequest, type Credential, type MidioraApi } from "./api.ts"
import type { Block } from "./tracker.ts"

// Blocks waiting to be sent (kept while offline) and today's sent blocks (for "what was
// captured today"). Kept in the extension's local storage, which only this extension can read.

export const MAX_PENDING = 5_000
export const BATCH_SIZE = 200

export interface QueueState {
  pending: ActivityRequest[]
  sent: ActivityRequest[]
}

export const emptyQueue = (): QueueState => ({ pending: [], sent: [] })

/** The queue as it was stored; what is damaged is left out, so that one bad block does not stop everything. */
export function wholeQueue(stored: unknown): QueueState {
  const list = (value: unknown) =>
    (Array.isArray(value) ? value : []).filter((a): a is ActivityRequest =>
      typeof a === "object" && a !== null && typeof a.contentHash === "string" && !Number.isNaN(Date.parse(String(a.startedAt))) && !Number.isNaN(Date.parse(String(a.endedAt))))
  const queue = (typeof stored === "object" && stored !== null ? stored : {}) as Partial<QueueState>
  return { pending: list(queue.pending), sent: list(queue.sent) }
}

/** "Chrome", "Edge" or "Firefox", from the browser's own user agent. */
export function browserName(userAgent: string): string {
  if (/\bEdg\//.test(userAgent)) return "Edge"
  if (/\bFirefox\//.test(userAgent)) return "Firefox"
  return "Chrome"
}

/** A block as the server expects it. The hash makes a resent block a duplicate the server drops. */
export async function toRequest(block: Block, deviceId: string, app: string): Promise<ActivityRequest> {
  const startedAt = new Date(block.startedAt).toISOString()
  const data = new TextEncoder().encode(`${deviceId}|${startedAt}|${app}|${block.title ?? ""}`)
  const digest = new Uint8Array(await crypto.subtle.digest("SHA-256", data))
  const contentHash = Array.from(digest, (b) => b.toString(16).padStart(2, "0")).join("")
  return {
    source: "Browser",
    startedAt,
    endedAt: new Date(block.endedAt).toISOString(),
    app,
    title: block.title,
    reference: block.reference,
    contentHash,
    signals: block.signals.length ? block.signals : null,
  }
}

export function enqueue(queue: QueueState, items: ActivityRequest[]): QueueState {
  const pending = [...queue.pending, ...items]
  // Offline for a very long time: the oldest go first (the server would not keep them anyway).
  return { ...queue, pending: pending.length > MAX_PENDING ? pending.slice(pending.length - MAX_PENDING) : pending }
}

/** Sent blocks are kept only for today's overview. */
export function pruneSent(queue: QueueState, startOfToday: number): QueueState {
  return { ...queue, sent: queue.sent.filter((s) => Date.parse(s.startedAt) >= startOfToday) }
}

export function removePending(queue: QueueState, contentHash: string): QueueState {
  return { ...queue, pending: queue.pending.filter((p) => p.contentHash !== contentHash) }
}

export type SyncOutcome = "nothing" | "sent" | "offline" | "revoked"

export interface SyncResult {
  outcome: SyncOutcome
  queue: QueueState
  sent: number
  dropped: number
  message?: string
}

/**
 * Sends everything pending, in batches. A batch the server refuses is retried one block at a
 * time, so one bad block cannot hold up the rest; blocks refused on their own are dropped.
 */
export async function syncOnce(api: MidioraApi, credential: Credential, queue: QueueState): Promise<SyncResult> {
  if (queue.pending.length === 0) return { outcome: "nothing", queue, sent: 0, dropped: 0 }
  let pending = [...queue.pending]
  const sent = [...queue.sent]
  let count = 0
  let dropped = 0

  const fail = (error: unknown): SyncResult => {
    const kind = error instanceof ApiError ? error.kind : "offline"
    return {
      outcome: kind === "revoked" ? "revoked" : "offline",
      queue: { pending, sent },
      sent: count,
      dropped,
      message: error instanceof Error ? error.message : undefined,
    }
  }

  while (pending.length > 0) {
    const batch = pending.slice(0, BATCH_SIZE)
    try {
      await api.send(credential, batch)
      sent.push(...batch)
      count += batch.length
    } catch (error) {
      if (!(error instanceof ApiError) || error.kind !== "rejected") return fail(error)
      for (let i = 0; i < batch.length; i++) {
        try {
          await api.send(credential, [batch[i]])
          sent.push(batch[i])
          count++
        } catch (single) {
          if (!(single instanceof ApiError) || single.kind !== "rejected") {
            // Keep this block and everything after it for the next try.
            pending = [...batch.slice(i), ...pending.slice(batch.length)]
            return fail(single)
          }
          dropped++
        }
      }
    }
    pending = pending.slice(batch.length)
  }
  return { outcome: "sent", queue: { pending, sent }, sent: count, dropped }
}
